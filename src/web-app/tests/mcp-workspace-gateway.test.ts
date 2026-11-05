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

test("workspace setup sends the selected folders with editable repository names and short keys", async () => {
  const root = "C:\\Repositories"
  const listing = { path: root, parent: "C:\\", folders: ["api", "web"].map((name) => ({ name, path: `${root}\\${name}` })) }
  const controller = new AbortController()
  const requests: unknown[] = []
  const gateway = createMcpWorkspaceGateway({
    async callServerTool(request, options) {
      requests.push(request)
      if (request.name === "workspace_browse_folders") {
        assert.equal(options?.signal, controller.signal)
        return { content: [], structuredContent: listing }
      }
      return { content: [], structuredContent: { id: "draft", code: "epic-dev", name: "Epic Development" } }
    },
  })
  assert.deepEqual(await gateway.browseFolders(undefined, controller.signal), listing)
  const selected = (await gateway.browseFolders(root, controller.signal)).folders.map((folder) => ({
    path: folder.path, name: `${folder.name} service`, shortKey: folder.name.toUpperCase(),
  }))
  assert.deepEqual(await gateway.launchWorkspace("draft", "Epic Development", selected), { id: "draft", code: "epic-dev", name: "Epic Development" })
  assert.deepEqual(requests, [
    { name: "workspace_browse_folders", arguments: {} },
    { name: "workspace_browse_folders", arguments: { path: root } },
    { name: "workspace_launch", arguments: { draftId: "draft", name: "Epic Development", repositories: selected } },
  ])
})
