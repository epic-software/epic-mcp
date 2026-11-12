import assert from "node:assert/strict"
import { test } from "node:test"
import { createIndexGateway } from "../src/gateway.ts"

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
  await assert.rejects(gateway.requestSummary({}), /cannot send a summary request/)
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
