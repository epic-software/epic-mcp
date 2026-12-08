import { ToolError } from "@epic/web-ui/tools"
import assert from "node:assert/strict"
import { test } from "node:test"
import { ProtocolErrorCode } from "@modelcontextprotocol/client"
import { createIndexGateway, type IndexRequests } from "../src/features/index/gateway.ts"
import { attemptUpload } from "../src/features/index/upload-attempt.ts"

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

const uploadRequest: IndexRequests["upload"] = {
  uploadId: "upload", workspaceId: "team", shortKey: "research", folderId: "folder",
  fileName: "Evidence.md", contentBase64: "YQ==", title: null, description: "",
}
const dossierUploadRequest: IndexRequests["dossierUpload"] = {
  workspaceId: uploadRequest.workspaceId, shortKey: uploadRequest.shortKey, folderId: uploadRequest.folderId,
  fileName: uploadRequest.fileName, contentBase64: uploadRequest.contentBase64, title: null,
  dossierId: "dossier", uploadRevisionId: "revision", executiveSummary: null,
}

test("both upload tools distinguish refused sends, ruled-out commits and unknown outcomes", async () => {
  const refused = { isError: true, content: [{ type: "text", text: "Upload could not proceed." }] }
  for (const operation of ["upload", "dossierUpload"] as const) {
    const gateway = gatewayAnswering([
      () => ({ ...refused, _meta: { "epic/writeOutcome": "Rejected" } }),
      () => ({ ...refused, _meta: { "epic/writeOutcome": "NotCommitted" } }),
      () => refused,
      () => ({
        ...refused,
        structuredContent: { writeOutcome: "Rejected" },
        _meta: { "epic/failure": { code: "MOD102", failure: "OutcomeUnknown", writeOutcome: "Unknown" } },
      }),
    ])
    for (const expected of ["Rejected", "NotCommitted", undefined, "Unknown"]) {
      await assert.rejects(gateway.call(operation, operation === "upload" ? uploadRequest : dossierUploadRequest), (error) => {
        assert.ok(error instanceof ToolError)
        assert.equal(error.message, "Upload could not proceed.")
        assert.equal(error.writeOutcome, expected)
        assert.equal(error.code, expected === "Unknown" ? "MOD102" : undefined)
        return true
      })
    }
  }
})

test("a first pre-dispatch refusal releases the upload and preserves an already uncertain replay", async () => {
  const request = { ...uploadRequest, ...dossierUploadRequest }
  for (const operation of ["upload", "dossierUpload"] as const) {
    for (const code of [ProtocolErrorCode.ParseError, ProtocolErrorCode.InvalidRequest,
      ProtocolErrorCode.MethodNotFound, ProtocolErrorCode.InvalidParams, ProtocolErrorCode.InternalError, "REQUEST_TIMEOUT"]) {
      const cause = refusal("Host response", code)
      const deny = () => { throw cause }
      const gateway = gatewayAnswering([deny, deny])
      const send = (args: typeof request) => gateway.call(operation, args)
      const first = await attemptUpload(undefined, async () => request, send)
      assert.equal(first.status, "failed")
      assert.equal(first.request, typeof code === "number" && code !== ProtocolErrorCode.InternalError ? undefined : request)
      assert.equal((first.error as Error).cause ?? first.error, cause)
      const replay = await attemptUpload(request, async () => assert.fail("Prepared the file again"), send)
      assert.equal(replay.status, "failed")
      assert.equal(replay.request, request)
    }
  }
})

test("a successful upload must acknowledge the requested operation, destination and decoded byte count", async () => {
  const request = { ...uploadRequest,
    contentBase64: Buffer.from("é\r\n").toString("base64") }
  const dossierRequest = dossierUploadRequest
  const receipt = {
    uploadId: request.uploadId, destination: { workspaceId: request.workspaceId, shortKey: request.shortKey },
    documentId: "document", folderId: request.folderId, originalFileName: request.fileName, size: 4,
  }
  const dossier = { id: dossierRequest.dossierId, revisionId: dossierRequest.uploadRevisionId, title: "Dossier", description: "" }
  const gateway = gatewayAnswering([
    () => ({ content: [], structuredContent: { receipt: { ...receipt, uploadId: "other" }, created: true } }),
    () => ({ content: [], structuredContent: { receipt: { ...receipt, folderId: "other" }, created: true } }),
    () => ({ content: [], structuredContent: { receipt: { ...receipt, size: 3 }, created: true } }),
    () => ({ content: [], structuredContent: { receipt: { ...receipt, size: 8 }, created: false } }),
    () => ({ content: [], structuredContent: { receipt, created: false } }),
    () => ({ content: [], structuredContent: { ...dossier, id: "other" } }),
    () => ({ content: [], structuredContent: { ...dossier, revisionId: "other" } }),
    () => ({ content: [], structuredContent: dossier }),
  ])
  await assert.rejects(gateway.call("upload", request), /receipt for a different file upload/)
  await assert.rejects(gateway.call("upload", request), /receipt for a different file upload/)
  const send = (args: typeof request) => gateway.call("upload", args)
  const first = await attemptUpload(undefined, async () => request, send)
  assert.equal(first.status, "failed")
  assert.equal(first.request, request)
  const replay = await attemptUpload(first.request, async () => assert.fail("Prepared the file again"), send)
  assert.equal(replay.status, "failed")
  assert.equal(replay.request, request)
  assert.deepEqual(await gateway.call("upload", request), { receipt, created: false })
  await assert.rejects(gateway.call("dossierUpload", dossierRequest), /revision for a different dossier upload/)
  await assert.rejects(gateway.call("dossierUpload", dossierRequest), /revision for a different dossier upload/)
  assert.deepEqual(await gateway.call("dossierUpload", dossierRequest), dossier)
})

function refusal(message: string, code: number | string) {
  return Object.assign(new Error(message), { code })
}

test("a client that shows the app but refuses its first request is told what that means and where Epic works", async () => {
  const refused = refusal("MCP error -32603: IPC not available for MCP tool call", -32603)
  const gateway = gatewayAnswering([() => { throw refused }])

  await assert.rejects(gateway.call("catalog", {}), (error: Error) => {
    assert.match(error.message, /^This client displayed Epic but did not run its first request/)
    assert.match(error.message, /a client that fully supports MCP Apps/)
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
    assert.equal(error.message, "The client did not complete this Epic request. Client message: Unknown tool")
    return true
  })
  await assert.rejects(gateway.call("catalog", {}), { name: "ToolError", kind: "rejected", message: "Index access is not authorized." })
})

test("timeouts become transport failures and aborted callers skip dispatch", async () => {
  const timedOut = refusal("Request timed out", "REQUEST_TIMEOUT")
  await assert.rejects(gatewayAnswering([() => { throw timedOut }]).call("catalog", {}), (error) => error instanceof ToolError && error.kind === "transport" && error.cause === timedOut)

  let dispatches = 0
  const abort = new AbortController()
  abort.abort()
  await assert.rejects(gatewayAnswering([() => { dispatches++; throw new Error("Unexpected dispatch") }]).call("catalog", {}, abort.signal), (error) => error === abort.signal.reason)
  assert.equal(dispatches, 0)
})
