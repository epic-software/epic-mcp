import assert from "node:assert/strict"
import { test } from "node:test"
import { SdkError, SdkErrorCode } from "@modelcontextprotocol/client"
import { shape, text } from "@epic/web-ui/payload"
import { createToolClient, ToolError, type ToolBridge } from "../src/tools/tool-client.ts"

function readMcpTool<T>(bridge: ToolBridge, request: { name: string; arguments: Record<string, unknown> }, parse: import("@epic/web-ui/payload").Parser<T>, signal?: AbortSignal) {
  return createToolClient(bridge).call(request.name, request.arguments, parse, { signal })
}

const request = { name: "reviews_finding_detail", arguments: { workspaceId: "workspace-a", findingId: "finding" } }
const parse = shape<{ title: string }>({ title: text })

test("the read sends its captured scope and distinguishes refusals, transport failures and invalid replies", async () => {
  const signal = new AbortController().signal
  const refused = { isError: true, content: [{ type: "text" as const, text: "Finding unavailable." }] }
  await assert.rejects(readMcpTool({
    async callServerTool(actual, options) {
      assert.deepEqual(actual, request)
      assert.equal(options?.signal, signal)
      assert.equal(options?.timeout, 60_000)
      return refused
    },
  }, request, parse, signal), error => error instanceof ToolError && error.kind === "rejected" &&
    error.tool === request.name && error.message === "Finding unavailable.")

  const transportFailure = new Error("Host disconnected.")
  await assert.rejects(readMcpTool({ async callServerTool() { throw transportFailure } }, request, parse),
    error => error instanceof ToolError && error.kind === "transport" && error.cause === transportFailure)

  await assert.rejects(readMcpTool({ async callServerTool() { return { content: [] } } }, request, parse),
    error => error instanceof ToolError && error.kind === "invalid-response" && error.message.includes(request.name))
})

test("a cancelled MCP read skips dispatch and ignores a late host reply", async () => {
  const abort = new AbortController()
  let reply!: () => void
  const pending = new Promise<{ content: []; structuredContent: { title: string } }>(resolve => {
    reply = () => resolve({ content: [], structuredContent: { title: "Previous workspace" } })
  })
  const read = readMcpTool({ callServerTool: () => pending }, request, parse, abort.signal)
  const cancelled = new DOMException("Workspace changed.", "AbortError")
  abort.abort(cancelled)
  reply()
  await assert.rejects(read, error => error === cancelled)

  let dispatched = false
  await assert.rejects(readMcpTool({
    async callServerTool() {
      dispatched = true
      return { content: [], structuredContent: { title: "Previous workspace" } }
    },
  }, request, parse, abort.signal), error => error === cancelled)
  assert.equal(dispatched, false)
})

test("an SDK-invalid result is an invalid response and keeps its cause", async () => {
  const invalid = new SdkError(SdkErrorCode.InvalidResult, "Could not decode the tool result")
  await assert.rejects(readMcpTool({ async callServerTool() { throw invalid } }, request, parse),
    error => error instanceof ToolError && error.kind === "invalid-response" && error.cause === invalid)
})
