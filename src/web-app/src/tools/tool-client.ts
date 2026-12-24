import { ProtocolErrorCode, SdkErrorCode } from "@modelcontextprotocol/client"
import type { App } from "@modelcontextprotocol/ext-apps"
import { externalHttpUrl } from "@epic/web-ui/links"
import { parseToolResult, type Parser } from "@epic/web-ui/payload"
import type { LaunchAnswers } from "./launch-answers.ts"

export type ToolBridge = Pick<App, "callServerTool">
export type LinkBridge = Pick<App, "openLink">
export type MessageBridge = Pick<App, "getHostCapabilities" | "sendMessage">
export type ToolResult = Awaited<ReturnType<App["callServerTool"]>>
export type ToolFailureKind = "rejected" | "write-rejected" | "invalid-response" | "host-refused" | "transport"
export type WriteOutcome = "Rejected" | "NotCommitted" | "Unknown"

export class ToolError extends Error {
  readonly kind: ToolFailureKind
  readonly tool: string
  readonly code: string | undefined
  readonly writeOutcome: WriteOutcome | undefined
  /** What the failure is about, when the server names it. A caller decides by this name and never by the words of the message, which can be those of a host. */
  readonly member: string | undefined

  constructor(kind: ToolFailureKind, tool: string, message: string,
    options?: ErrorOptions & { code?: string; writeOutcome?: WriteOutcome; member?: string }) {
    super(message, options)
    this.name = "ToolError"
    this.kind = kind
    this.tool = tool
    this.code = options?.code
    this.writeOutcome = options?.writeOutcome
    this.member = options?.member
  }
}

export function errorMessage(failure: unknown, fallback: string) {
  return failure instanceof Error ? failure.message : fallback
}

export function toolResultMessage(result: ToolResult) {
  return result.content.find(block => block.type === "text")?.text
}

function failureDetails(result: ToolResult): { code?: string; writeOutcome?: WriteOutcome; member?: string } {
  const metadata = result._meta?.["epic/failure"]
  const failure = metadata && typeof metadata === "object" ? metadata : undefined
  const code = failure && "code" in failure && typeof failure.code === "string" ? failure.code : undefined
  const member = failure && "member" in failure && typeof failure.member === "string" ? failure.member : undefined
  const outcome = failure && "writeOutcome" in failure ? failure.writeOutcome : result._meta?.["epic/writeOutcome"]
  const writeOutcome = outcome === "Rejected" || outcome === "NotCommitted" || outcome === "Unknown" ? outcome : undefined
  return { code, writeOutcome, member }
}

function hostFailure(tool: string, failure: unknown, reachedServer: boolean) {
  const code = failure instanceof Error && "code" in failure ? failure.code : undefined
  if (code === SdkErrorCode.InvalidResult)
    return new ToolError("invalid-response", tool, errorMessage(failure, "Invalid response from Epic."), { cause: failure })
  if (typeof code !== "number")
    return new ToolError("transport", tool, errorMessage(failure, "Could not reach Epic for " + tool + "."), { cause: failure })
  const detail = errorMessage(failure, "").replace(/^MCP error -?\d+: /, "")
  const lead = reachedServer
    ? "The client did not complete this Epic request."
    : "This client displayed Epic but did not run its first request. Use a client that fully supports MCP Apps."
  const rejectedBeforeDispatch = code === ProtocolErrorCode.ParseError || code === ProtocolErrorCode.InvalidRequest
    || code === ProtocolErrorCode.MethodNotFound || code === ProtocolErrorCode.InvalidParams
  return new ToolError("host-refused", tool, detail ? lead + " Client message: " + detail : lead, {
    cause: failure, writeOutcome: rejectedBeforeDispatch ? "Rejected" : undefined,
  })
}

export interface ToolClient {
  call<T>(tool: string, args: Record<string, unknown>, parse: Parser<T>, options?: { signal?: AbortSignal; timeout?: number }): Promise<T>
}

/**
 * Answers some tool calls in place of the host, for a client that does not run the app's tool calls. Its answer is
 * shaped like a tool result, so the parsers and the error paths of a call stay those of the host's answer. It fails
 * with a ToolError when it cannot reach what it reads from.
 */
export interface ToolStandIn {
  /** The answer to this call, or undefined when the stand-in leaves the call to the launch answers and the host. */
  answer(tool: string, args: Record<string, unknown>, options: { signal?: AbortSignal; timeout: number }): Promise<ToolResult> | undefined
}

const clients = new WeakMap<ToolBridge, ToolClient>()
const launchAnswers = new WeakMap<ToolBridge, LaunchAnswers>()
const standIns = new WeakMap<ToolBridge, ToolStandIn>()

/** Lets a stand-in answer the calls it takes, before the launch answers and the host. Every launch replaces the stand-in of the one before. */
export function provideToolStandIn(bridge: ToolBridge, standIn: ToolStandIn | undefined) {
  if (standIn) standIns.set(bridge, standIn)
  else standIns.delete(bridge)
}

/** The stand-in that answers calls for this bridge, if the current launch provided one. */
export function toolStandIn(bridge: ToolBridge): ToolStandIn | undefined {
  return standIns.get(bridge)
}

async function standInAnswer(tool: string, pending: Promise<ToolResult>, signal: AbortSignal | undefined) {
  try {
    return await pending
  } catch (failure) {
    signal?.throwIfAborted()
    if (failure instanceof ToolError) throw failure
    throw new ToolError("transport", tool, "Epic could not reach the host.")
  }
}

/**
 * Remembers what the current launch already answered, for a client that does not run the app's tool calls. A request
 * that matches an answer is served from it. Without answers every request goes to the host.
 */
export function provideLaunchAnswers(bridge: ToolBridge, answers: LaunchAnswers | undefined) {
  if (answers) launchAnswers.set(bridge, answers)
  else launchAnswers.delete(bridge)
}

export function createToolClient(bridge: ToolBridge): ToolClient {
  const existing = clients.get(bridge)
  if (existing) return existing
  let reachedServer = false
  const client: ToolClient = {
    async call(tool, args, parse, { signal, timeout = 60_000 } = {}) {
      signal?.throwIfAborted()
      const pending = standIns.get(bridge)?.answer(tool, args, { signal, timeout })
      let result = pending !== undefined ? await standInAnswer(tool, pending, signal) : launchAnswers.get(bridge)?.find(tool, args)
      signal?.throwIfAborted()
      // An answer of a stand-in or of the launch did not pass through the host, so it says nothing about whether the host runs a call.
      if (!result) {
        try {
          result = await bridge.callServerTool({ name: tool, arguments: args }, { signal, timeout })
        } catch (failure) {
          signal?.throwIfAborted()
          if (failure instanceof Error && failure.name === "AbortError") throw failure
          throw hostFailure(tool, failure, reachedServer)
        }
        signal?.throwIfAborted()
        reachedServer = true
      }
      if (result.isError) {
        const details = failureDetails(result)
        const rejected = details.writeOutcome === "Rejected" || details.writeOutcome === "NotCommitted"
        throw new ToolError(rejected ? "write-rejected" : "rejected", tool,
          toolResultMessage(result) || "Epic could not complete " + tool + ".", details)
      }
      try {
        return parseToolResult(tool, parse, result.structuredContent)
      } catch (failure) {
        throw new ToolError("invalid-response", tool, errorMessage(failure, "Invalid response from " + tool + "."), { cause: failure })
      }
    },
  }
  clients.set(bridge, client)
  return client
}

export async function openExternalLink(bridge: LinkBridge, url: string) {
  const target = externalHttpUrl(url)
  if (!target) throw new Error("Only HTTP and HTTPS links can be opened.")
  const result = await bridge.openLink({ url: target })
  if (result.isError) throw new Error("The host could not open this link.")
}
