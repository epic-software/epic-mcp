import assert from "node:assert/strict"
import { test } from "node:test"
import { createIndexGateway, DossierUploadRejected } from "../src/gateway.ts"

test("the Index gateway calls its own MCP tools and sends the summary request through the host", async () => {
  const input = { workspaceId: "team", shortKey: "research", documentId: "abcdefgh", suggestTitle: true }
  const gateway = createIndexGateway({
    getHostCapabilities: () => ({ message: { text: {} } }),
    async openLink() { assert.fail("Opened a link during a summary request.") },
    async callServerTool(params) {
      assert.deepEqual(params, { name: "index_document_summary_request", arguments: input })
      return { content: [], structuredContent: { requestId: "request-42", suggestTitle: true } }
    },
    async sendMessage(message) {
      assert.equal(message.role, "user")
      const [content] = message.content
      assert.equal(content.type, "text")
      assert.match(content.text, /index_document_summary_read\(requestId\)/)
      assert.match(content.text, /index_document_summary_save\(requestId, sentences\)/)
      assert.match(content.text, /suggestedTitle/)
      assert.match(content.text, /\{"requestId":"request-42"\}$/)
      return {}
    },
  })

  assert.deepEqual(await gateway.requestSummary(input), { requestId: "request-42", delivery: "accepted" })
})

test("a host without conversation messages cannot reserve a summary request", async () => {
  const gateway = createIndexGateway({
    getHostCapabilities: () => ({}),
    async openLink() { assert.fail("Opened a link without user navigation.") },
    async callServerTool() { assert.fail("Reserved a summary request without a conversation host.") },
    async sendMessage() { assert.fail("Sent a message without host support.") },
  })

  assert.equal(gateway.canMessage, false)
  await assert.rejects(gateway.requestSummary({ workspaceId: "workspace", shortKey: "KB", documentId: "document", suggestTitle: false }), /cannot send a summary request/)
})

test("external links use the host and surface application errors and rejected requests", async () => {
  for (const outcome of ["opened", "blocked", "rejected"]) {
    const calls: string[] = []
    const gateway = createIndexGateway({
      getHostCapabilities: () => ({}),
      async callServerTool() { assert.fail("Called a server tool to open a link.") },
      async sendMessage() { assert.fail("Sent a message to open a link.") },
      async openLink({ url }) {
        calls.push(url)
        if (outcome === "rejected") throw new Error("Host unavailable.")
        return { isError: outcome === "blocked" }
      },
    })
    const opened = gateway.openExternalLink("https://example.com/evidence")
    if (outcome === "opened") await opened
    else await assert.rejects(opened, outcome === "blocked" ? /could not open/ : /Host unavailable/)
    assert.deepEqual(calls, ["https://example.com/evidence"])
  }
})

test("only HTTP and HTTPS destinations are passed to the host", async () => {
  const calls: string[] = []
  const gateway = createIndexGateway({
    getHostCapabilities: () => ({}),
    async callServerTool() { assert.fail("Called a server tool to open a link.") },
    async sendMessage() { assert.fail("Sent a message to open a link.") },
    async openLink({ url }) {
      calls.push(url)
      return {}
    },
  })
  for (const url of ["javascript:alert(1)", "data:text/html,hello", "file:///report.md", "mailto:reader@example.com", "/report", ""])
    await assert.rejects(gateway.openExternalLink(url), /Only HTTP and HTTPS/)
  await gateway.openExternalLink("http://example.com:8080/report")
  assert.deepEqual(calls, ["http://example.com:8080/report"])
})

function gatewayAnswering(answers: Array<() => unknown>) {
  return createIndexGateway({
    getHostCapabilities: () => ({}),
    async openLink() { assert.fail("Opened a link during an Index request.") },
    async sendMessage() { assert.fail("Sent a message during an Index request.") },
    async callServerTool() { return answers.shift()!() as never },
  })
}

test("the dossier upload gateway distinguishes a tagged refusal from an unknown write outcome", async () => {
  const refused = { isError: true, content: [{ type: "text", text: "The filename is already taken." }] }
  const gateway = gatewayAnswering([
    () => ({ ...refused, structuredContent: { writeOutcome: "Rejected" } }),
    () => refused,
    () => ({ ...refused, structuredContent: { writeOutcome: "Unknown" } }),
  ])

  await assert.rejects(gateway.call("dossierUpload", { workspaceId: "workspace", shortKey: "KB", dossierId: "dossier", uploadRevisionId: "revision", folderId: null, fileName: "Readme.md", contentBase64: "ZQ==", title: null, executiveSummary: null }), DossierUploadRejected)
  for (const _ of [1, 2]) {
    await assert.rejects(gateway.call("dossierUpload", { workspaceId: "workspace", shortKey: "KB", dossierId: "dossier", uploadRevisionId: "revision", folderId: null, fileName: "Readme.md", contentBase64: "ZQ==", title: null, executiveSummary: null }), (error) => {
      assert.ok(error instanceof Error && !(error instanceof DossierUploadRejected))
      assert.equal(error.message, "The filename is already taken.")
      return true
    })
  }
})

function refusal(message: string, code: number | string) {
  return Object.assign(new Error(message), { code })
}

test("a client that shows the app but refuses its first request is told what that means and where Epic works", async () => {
  const refused = refusal("MCP error -32603: IPC not available for MCP tool call", -32603)
  const gateway = gatewayAnswering([() => { throw refused }])

  await assert.rejects(gateway.call("catalog", {}), (error: Error) => {
    assert.match(error.message, /^This client displayed Epic Index but did not run its first request/)
    assert.match(error.message, /a client that fully supports MCP Apps/)
    assert.match(error.message, /\.\/epic\.ps1 index/)
    assert.match(error.message, /Client message: IPC not available for MCP tool call$/)
    assert.equal(error.cause, refused)
    return true
  })
})

test("once a request has reached Epic, a later refusal is reported without doubting the client's app support", async () => {
  const catalog = { workspaces: [], indexes: [], folders: [], documents: [] }
  const gateway = gatewayAnswering([
    () => ({ content: [], structuredContent: catalog }),
    () => { throw refusal("Unknown tool", -32602) },
    () => ({ isError: true, content: [{ type: "text", text: "Index access is not authorized." }] }),
  ])

  assert.deepEqual(await gateway.call("catalog", {}), catalog)
  await assert.rejects(gateway.call("dossiers", { workspaceId: "workspace", shortKey: "KB" }), (error: Error) => {
    assert.equal(error.message, "The client did not complete this Index request. Client message: Unknown tool")
    return true
  })
  await assert.rejects(gateway.call("catalog", {}), /^Error: Index access is not authorized\.$/)
})

test("timed-out and cancelled requests keep their own errors", async () => {
  const timedOut = refusal("Request timed out", "REQUEST_TIMEOUT")
  await assert.rejects(gatewayAnswering([() => { throw timedOut }]).call("catalog", {}), (error) => error === timedOut)

  const cancelled = refusal("Cancelled by navigation", -32800)
  const abort = new AbortController()
  abort.abort()
  await assert.rejects(gatewayAnswering([() => { throw cancelled }]).call("catalog", {}, abort.signal), (error) => error === cancelled)
})
