import assert from "node:assert/strict"
import { test } from "node:test"

import { createMcpWorkspaceGateway } from "../src/lib/mcp-workspace-gateway.ts"
import { modelFixture } from "./model-fixture.ts"

test("the gateway uses structured results and passes the model read cancellation signal to the bridge", async () => {
  const model = modelFixture()
  const controller = new AbortController()
  const gateway = createMcpWorkspaceGateway({
    async openLink() { throw new Error("Unexpected external link.") },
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
    async openLink() { throw new Error("Unexpected external link.") },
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
    async openLink() { throw new Error("Unexpected external link.") },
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


test("settings reads preserve cancellation and saves send preferences without credentials", async () => {
  const requests: unknown[] = []
  const controller = new AbortController()
  const settings = { azureDevOpsOrganizationUrl: "https://dev.azure.com/contoso", azureDevOpsCommentWritingStyle: "Use short sentences.", azureDevOpsPatConfigured: true }
  const gateway = createMcpWorkspaceGateway({
    async openLink() { throw new Error("Unexpected external link.") },
    async callServerTool(request, options) {
      requests.push(request)
      if (request.name === "workspace_settings_get") assert.equal(options?.signal, controller.signal)
      return { content: [], structuredContent: { ...settings } }
    },
  })
  assert.deepEqual(await gateway.readSettings(controller.signal), settings)
  assert.deepEqual(await gateway.saveSettings({ azureDevOpsOrganizationUrl: settings.azureDevOpsOrganizationUrl, azureDevOpsCommentWritingStyle: settings.azureDevOpsCommentWritingStyle }), settings)
  assert.deepEqual(requests, [
    { name: "workspace_settings_get", arguments: {} },
    { name: "workspace_settings_save", arguments: { azureDevOpsOrganizationUrl: settings.azureDevOpsOrganizationUrl, azureDevOpsCommentWritingStyle: settings.azureDevOpsCommentWritingStyle } },
  ])
})

test("repository browsing stays read-only and review and detail calls preserve their explicit scope", async () => {
  const controller = new AbortController()
  const requests: unknown[] = []
  const identity = { repository: { provider: "example", organization: "team", nativeRepositoryId: "repo" }, reference: "external:review/42" }
  const summary = { identity, number: null, createdBy: "Alex Morgan", description: "Provider description", isLocal: true }
  const repositories = [{ repositoryId: "repo", pullRequests: [{ ...summary, isLocal: false }] }]
  const gateway = createMcpWorkspaceGateway({
    async openLink() { throw new Error("Unexpected external link.") },
    async callServerTool(request, options) {
      requests.push(request)
      if (request.name === "workspace_review_catalog") {
        assert.equal(options?.signal, controller.signal)
        return { content: [], structuredContent: { repositories } }
      }
      if (request.name === "workspace_pull_request_detail") {
        assert.equal(options?.signal, controller.signal)
        return { content: [], structuredContent: { repositoryId: "repo", repositoryName: "Repository", details: { summary, commentCount: 4 } } }
      }
      assert.equal(options?.signal, controller.signal)
      return { content: [], structuredContent: summary }
    },
  }, "workspace-a")
  assert.deepEqual(await gateway.readReviewCatalog(controller.signal), repositories)
  assert.deepEqual(await gateway.reviewPullRequest("repo", identity, controller.signal), summary)
  const detail = await gateway.readPullRequestDetail("repo", identity, controller.signal)
  assert.equal(detail.repositoryId, "repo")
  assert.equal(detail.details.commentCount, 4)
  assert.deepEqual(requests, [
    { name: "workspace_review_catalog", arguments: { workspaceId: "workspace-a" } },
    { name: "workspace_pull_request_review", arguments: { workspaceId: "workspace-a", repositoryId: "repo", identity } },
    { name: "workspace_pull_request_detail", arguments: { workspaceId: "workspace-a", repositoryId: "repo", identity } },
  ])
})


test("Azure DevOps links open through the MCP host and surface blocked navigation", async () => {
  const url = "https://dev.azure.com/contoso/project/_git/repo/pullrequest/42"
  const calls: unknown[] = []
  const gateway = createMcpWorkspaceGateway({
    async callServerTool() { throw new Error("Unexpected server tool.") },
    async openLink(request) {
      calls.push(request)
      return calls.length === 1 ? {} : { isError: true }
    },
  })
  await gateway.openExternalLink(url)
  await assert.rejects(gateway.openExternalLink(url), /host could not open/)
  assert.deepEqual(calls, [{ url }, { url }])
})

test("repository changes use repository tools and pass the list endpoints to the selected patch", async () => {
  const calls: [unknown, AbortSignal | undefined][] = []
  const file = { path: "both.txt", layer: "staged", status: "M" } as const
  const list = { branch: "feature", headCommit: "head", baseRef: null, baseCommit: null, files: [file] }
  const patch = { state: "text", text: "+staged\n" }
  const gateway = createMcpWorkspaceGateway({
    async callServerTool(request, options) {
      calls.push([request, options?.signal])
      return { content: [], structuredContent: request.name.endsWith("_list") ? list : patch }
    },
    async openLink() { return {} },
  }, "workspace")
  const { signal } = new AbortController()

  assert.deepEqual(await gateway.listRepositoryChanges("repo", "workingTree", signal), list)
  assert.deepEqual(await gateway.readRepositoryPatch("repo", file, list.headCommit, list.baseCommit, signal), patch)
  assert.deepEqual(calls, [
    [{ name: "repository_changes_list", arguments: { workspaceId: "workspace", repositoryId: "repo", comparison: "workingTree" } }, signal],
    [{ name: "repository_changes_patch", arguments: { workspaceId: "workspace", repositoryId: "repo", layer: "staged", path: "both.txt", headCommit: "head", baseCommit: null } }, signal],
  ])
})
