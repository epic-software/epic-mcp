import assert from "node:assert/strict"
import { test } from "node:test"

import { createMcpWorkspaceGateway } from "../src/lib/mcp-workspace-gateway.ts"
import { modelFixture } from "./model-fixture.ts"

test("the gateway uses structured results and passes the model read cancellation signal to the bridge", async () => {
  const model = modelFixture()
  const controller = new AbortController()
  const gateway = createMcpWorkspaceGateway({
    async callServerTool(request, options) {
      assert.deepEqual(request, { name: "workspace_model_get", arguments: {} })
      assert.equal(options?.signal, controller.signal)
      return { content: [], structuredContent: { ...model } }
    },
  })
  assert.deepEqual(await gateway.readModel(controller.signal), model)
})

test("the gateway surfaces application errors from mutations", async () => {
  const gateway = createMcpWorkspaceGateway({
    async callServerTool(request) {
      assert.deepEqual(request, { name: "workspace_field_delete", arguments: { contextId: "context", conceptId: "concept", id: "field" } })
      return { isError: true, content: [{ type: "text", text: "Field not found in this definition." }] }
    },
  })
  await assert.rejects(gateway.removeField("context", "concept", "field"), /Field not found/)
})
