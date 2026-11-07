import assert from "node:assert/strict"
import { test } from "node:test"
import { createIndexGateway } from "../src/gateway.ts"

test("the Index gateway calls its own MCP tools and sends the summary request through the host", async () => {
  const input = { workspaceId: "team", shortKey: "research", documentId: "abcdefgh", suggestTitle: true }
  const gateway = createIndexGateway({
    getHostCapabilities: () => ({ message: { text: {} } }),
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
    async callServerTool() { assert.fail("Reserved a summary request without a conversation host.") },
    async sendMessage() { assert.fail("Sent a message without host support.") },
  })

  assert.equal(gateway.canMessage, false)
  await assert.rejects(gateway.requestSummary({}), /cannot send a summary request/)
})
