import { parseToolResult, PayloadMismatch, type Parser } from "@epic/web-ui/payload"
import { SdkErrorCode } from "@modelcontextprotocol/client"
import type { App } from "@modelcontextprotocol/ext-apps"

type ScopedRead = {
  name: string
  arguments: Record<string, unknown> & { workspaceId: string }
}

type ReadFailure = "tool-rejected" | "invalid-response" | "transport-failure"

export class McpReadError extends Error {
  readonly kind: ReadFailure
  readonly operation: string
  readonly workspaceId: string

  constructor(kind: ReadFailure, request: ScopedRead, message: string, cause?: unknown) {
    super(message, { cause })
    this.name = "McpReadError"
    this.kind = kind
    this.operation = request.name
    this.workspaceId = request.arguments.workspaceId
  }
}

export async function readMcpTool<T>(app: Pick<App, "callServerTool">, request: ScopedRead, parse: Parser<T>,
  signal?: AbortSignal): Promise<T> {
  signal?.throwIfAborted()
  let result: Awaited<ReturnType<App["callServerTool"]>>
  try {
    result = await app.callServerTool(request, { signal })
  } catch (error) {
    signal?.throwIfAborted()
    if (error instanceof Error && error.name === "AbortError") throw error
    if (error instanceof Error && "code" in error && error.code === SdkErrorCode.InvalidResult) {
      throw new McpReadError("invalid-response", request, error.message, error)
    }
    throw new McpReadError("transport-failure", request,
      error instanceof Error ? error.message : "Could not reach Epic for " + request.name + ".", error)
  }

  // A host can finish a request after its caller has left the workspace.
  signal?.throwIfAborted()
  if (result.isError) {
    const message = result.content.find(block => block.type === "text")?.text
    throw new McpReadError("tool-rejected", request, message || "Unable to complete the Workspace operation.")
  }

  try {
    return parseToolResult(request.name, parse, result.structuredContent)
  } catch (error) {
    if (!(error instanceof Error && error.cause instanceof PayloadMismatch)) throw error
    throw new McpReadError("invalid-response", request, error.message, error)
  }
}
