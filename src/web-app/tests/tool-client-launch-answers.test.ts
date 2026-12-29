import assert from "node:assert/strict"
import { test } from "node:test"
import { launchAnswersKey, readLaunchAnswers } from "../src/tools/launch-answers.ts"
import { createToolClient, provideLaunchAnswers, ToolError, type ToolResult } from "../src/tools/tool-client.ts"
import { createIndexGateway } from "../src/features/index/gateway.ts"

type Sent = { name: string; arguments?: Record<string, unknown> }

/** A host that records each call it receives and answers it with the catalog it is given. */
function recordingHost(answer: unknown = { workspaces: [], indexes: [] }) {
  const sent: Sent[] = []
  return {
    sent,
    getHostCapabilities: () => ({}),
    async openLink() { assert.fail("Opened a link during a read.") },
    async sendMessage() { assert.fail("Sent a message during a read.") },
    async callServerTool(params: Sent): Promise<ToolResult> {
      sent.push(params)
      return { content: [], structuredContent: answer as Record<string, unknown> }
    },
  }
}

function launchAnswers(...entries: { tool: string; arguments: Record<string, unknown>; result: unknown }[]) {
  return readLaunchAnswers({ [launchAnswersKey]: { readAt: "2026-12-15T10:00:00+00:00", answers: entries } })
}

const passThrough = (value: unknown) => value
const launchCatalog = { workspaces: [{ id: "team", code: "TM", name: "Team" }], indexes: [] }

test("a request with a launch answer is answered without a call to the host", async () => {
  const host = recordingHost()
  provideLaunchAnswers(host, launchAnswers({ tool: "index_catalog", arguments: {}, result: { content: [], structuredContent: launchCatalog } }))

  await createToolClient(host).call("index_catalog", {}, passThrough)

  assert.deepEqual(host.sent, [])
})

test("a request with a launch answer gets the data of that answer", async () => {
  const host = recordingHost()
  provideLaunchAnswers(host, launchAnswers({ tool: "index_catalog", arguments: {}, result: { content: [], structuredContent: launchCatalog } }))

  assert.deepEqual(await createToolClient(host).call("index_catalog", {}, passThrough), launchCatalog)
})

test("a request without a launch answer reaches the host", async () => {
  const host = recordingHost()
  provideLaunchAnswers(host, launchAnswers({ tool: "index_catalog", arguments: {}, result: { content: [], structuredContent: launchCatalog } }))

  await createToolClient(host).call("index_sources", { workspaceId: "team", shortKey: "GUIDE" }, passThrough)

  assert.deepEqual(host.sent, [{ name: "index_sources", arguments: { workspaceId: "team", shortKey: "GUIDE" } }])
})

test("an error answer of the launch fails the request as the live call would", async () => {
  const host = recordingHost()
  provideLaunchAnswers(host, launchAnswers({ tool: "index_catalog", arguments: {}, result: {
    isError: true, content: [{ type: "text", text: "Sign-in required. Sign in to the host again." }],
    _meta: { "epic/failure": { code: "MOD101" } },
  } }))

  await assert.rejects(createToolClient(host).call("index_catalog", {}, passThrough), (error: unknown) => {
    assert.ok(error instanceof ToolError)
    assert.deepEqual({ kind: error.kind, message: error.message, code: error.code },
      { kind: "rejected", message: "Sign-in required. Sign in to the host again.", code: "MOD101" })
    return true
  })
})

test("after the answers of a launch are withdrawn, the request goes to the host", async () => {
  const host = recordingHost()
  provideLaunchAnswers(host, launchAnswers({ tool: "index_catalog", arguments: {}, result: { content: [], structuredContent: launchCatalog } }))
  provideLaunchAnswers(host, undefined)

  await createToolClient(host).call("index_catalog", {}, passThrough)

  assert.deepEqual(host.sent, [{ name: "index_catalog", arguments: {} }])
})

test("a refusal after a launch answer still reads as a client that did not run its first request", async () => {
  const host = recordingHost()
  host.callServerTool = async () => { throw Object.assign(new Error("MCP error -32603: IPC not available"), { code: -32603 }) }
  provideLaunchAnswers(host, launchAnswers({ tool: "index_catalog", arguments: {}, result: { content: [], structuredContent: launchCatalog } }))
  const client = createToolClient(host)
  await client.call("index_catalog", {}, passThrough)

  await assert.rejects(client.call("index_sources", { workspaceId: "team", shortKey: "GUIDE" }, passThrough),
    { name: "ToolError", kind: "host-refused", message: /^This client displayed Epic but did not run its first request/ })
})

test("the Index gateway of a connected installation reads the connected catalog from the launch", async () => {
  const host = recordingHost()
  const catalog = { workspaces: [{ id: "team", code: "TM", name: "Team" }],
    indexes: [{ workspaceId: "team", shortKey: "GUIDE", title: "Guide", description: "" }] }
  provideLaunchAnswers(host, launchAnswers(
    { tool: "index_catalog", arguments: { storage: "local" }, result: { content: [], structuredContent: { workspaces: [], indexes: [] } } },
    { tool: "index_catalog", arguments: { storage: "connected" }, result: { content: [], structuredContent: catalog } },
  ))

  const read = await createIndexGateway(host, undefined, { connected: true }).call("catalog", {})

  assert.deepEqual(read.indexes, catalog.indexes)
})
