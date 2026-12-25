import type { McpUiStyles } from "@modelcontextprotocol/ext-apps"
import { AppBridge } from "@modelcontextprotocol/ext-apps/app-bridge"
import { parsers } from "../../web-wire-parsers"

type Call = Parameters<NonNullable<AppBridge["oncalltool"]>>[0]
type Result = Awaited<ReturnType<NonNullable<AppBridge["oncalltool"]>>>
export type Tool = (args: Call["arguments"], name: string) => Result | undefined | Promise<Result | undefined>

const unparsed = new WeakSet<object>()

/** Marks a reply a case makes malformed on purpose. The fake host passes it to the app unparsed. */
export function malformed<T extends object>(reply: T): T {
  unparsed.add(reply)
  return reply
}

/**
 * Parses a successful reply with the app's parser for the tool, so a hand-written reply that drifts from the host's
 * shape fails at its source. The failure is also recorded on the page, for a case in which no assertion reads the reply.
 */
export function parsed<T extends { isError?: boolean; structuredContent?: unknown }>(tool: string, reply: T): T {
  if (reply.isError || unparsed.has(reply)) return reply
  try {
    if (!Object.hasOwn(parsers, tool)) throw new Error("the fake host has no parser for it")
    parsers[tool](reply.structuredContent, "")
  } catch (failure) {
    const message = `The fake ${tool} reply does not parse: ${failure instanceof Error ? failure.message : String(failure)}`
    document.documentElement.dataset.unparsedFakeReply = message
    throw new Error(message)
  }
  return reply
}

// The Index tools that the storage on the host answers here: this host states no more than the first slice of connected
// mode. A case for a host that offers dossiers answers them itself, before the call comes here (fixtures/local-copy-host).
const hostSlice = new Set(["index_catalog", "index_sources", "index_create", "index_folder_create", "index_upload", "index_document_read"])

/**
 * What a connected installation answers when a call names the storage on the host for an Index tool outside that
 * slice: the refusal of the real store, in its words and with its failure kind. No handler of a case runs for such a
 * call, so a case cannot answer a dossier or a summary of this host with a success that the real store never gives.
 */
function refusedByHost(name: string, args: Call["arguments"]): Result | undefined {
  if (args?.storage !== "connected" || !name.startsWith("index_") || hostSlice.has(name)) return
  return { isError: true, _meta: { "epic/failure": { code: "MOD103", failure: "Validation", member: "operation" } },
    content: [{ type: "text", text: "This Index operation is not available for connected indexes yet. " + (name.startsWith("index_document_summary")
      ? "Summaries work for local indexes only." : "The host that this installation is connected to does not offer it.") }] }
}

const hostStyles = {
  "--color-background-primary": "#ff0000", "--color-text-primary": "#00ff00", "--font-sans": "Georgia, serif", "--font-mono": "Georgia, serif",
  "--font-weight-medium": "900", "--font-weight-semibold": "900", "--shadow-md": "0 0 9px red",
} as McpUiStyles

/**
 * With `takesMessages` the host offers to put a message of the app in the conversation, and accepts each one. Without
 * `runsToolCalls` the host is like a client that shows the app but offers no server tools: it refuses every call.
 * With `ownStyles` the host is dark and offers its own colours, fonts and font weights.
 */
export function fakeHost({ tools, takesMessages = false, runsToolCalls = true, ownStyles = false }: {
  tools: Record<string, Tool>; takesMessages?: boolean; runsToolCalls?: boolean; ownStyles?: boolean
}) {
  const bridge = new AppBridge(null, { name: "Epic test host", version: "1.0.0" },
    { ...(runsToolCalls ? { serverTools: {} } : {}), serverResources: {}, ...(takesMessages ? { message: { text: {} } } : {}) },
    { hostContext: ownStyles ? { theme: "dark", styles: { variables: hostStyles } } : { theme: "light" } })
  if (takesMessages) bridge.onmessage = async () => ({})
  bridge.oncalltool = async ({ name, arguments: args }) => {
    if (!runsToolCalls) throw new Error("IPC not available for MCP tool call")
    const handler = Object.hasOwn(tools, name) ? tools[name] : undefined
    const reply = refusedByHost(name, args) ?? await handler?.(args, name)
    if (!reply) throw new Error("Unexpected tool or arguments: " + name)
    return parsed(name, reply)
  }
  return bridge
}
