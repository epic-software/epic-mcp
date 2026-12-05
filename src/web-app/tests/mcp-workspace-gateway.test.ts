import assert from "node:assert/strict"
import { test } from "node:test"

import { createMcpWorkspaceGateway } from "../src/lib/mcp-workspace-gateway.ts"
import { ReviewDecisionRejected, ReviewWriteRejected } from "../src/lib/review-gateway.ts"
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


test("settings discovery and edits use owner-scoped tools and preserve cancellation", async () => {
  const requests: unknown[] = []
  const controller = new AbortController()
  const page = { id: "connector.ado", title: "Azure DevOps", fields: [] }
  const settings = { azureDevOpsOrganizationUrl: "https://dev.azure.com/contoso", azureDevOpsCommentWritingStyle: "Use short sentences.", azureDevOpsPatConfigured: true }
  const gateway = createMcpWorkspaceGateway({
    async openLink() { throw new Error("Unexpected external link.") },
    async callServerTool(request, options) {
      requests.push(request)
      assert.equal(options?.signal, controller.signal)
      return { content: [], structuredContent: request.name === "settings_pages_list" ? { pages: [page] } : { ...settings } }
    },
  })
  assert.deepEqual(await gateway.listSettingsPages(controller.signal), [page])
  assert.deepEqual(await gateway.getSettingsPage(page.id, controller.signal), settings)
  const values = { azureDevOpsOrganizationUrl: settings.azureDevOpsOrganizationUrl, azureDevOpsCommentWritingStyle: settings.azureDevOpsCommentWritingStyle }
  assert.deepEqual(await gateway.saveSettingsPage(page.id, values, controller.signal), settings)
  assert.deepEqual(requests, [
    { name: "settings_pages_list", arguments: {} },
    { name: "settings_page_get", arguments: { pageId: page.id } },
    { name: "settings_page_save", arguments: { pageId: page.id, values } },
  ])
})

test("repository browsing stays read-only and review and detail calls preserve their explicit scope", async () => {
  const controller = new AbortController()
  const requests: unknown[] = []
  const identity = { repository: { provider: "example", organization: "team", nativeRepositoryId: "repo" }, reference: "external:review/42" }
  const summary = { identity, number: null, externalReference: "review/42", title: null, createdBy: "Alex Morgan", description: "Provider description",
    status: null, isDraft: null, webUrl: null, observedAtUtc: "2026-11-12T10:00:00Z", isLocal: true }
  const repositories = [{ workspaceName: "Workspace", repositoryName: "Repository", shortName: null, checkoutPath: null, repositoryId: "repo",
    loadError: null, pullRequests: [{ ...summary, isLocal: false }] }]
  const details = { summary, createdBy: "Alex Morgan", sourceBranch: "feature", targetBranch: "main", description: null, mergeStatus: "succeeded",
    requiredApprovals: null, activeThreads: 0, resolvedThreads: 0, commentCount: 4, commits: [], changes: [], reviewers: [], policies: [] }
  const gateway = createMcpWorkspaceGateway({
    async openLink() { throw new Error("Unexpected external link.") },
    async callServerTool(request, options) {
      requests.push(request)
      if (request.name === "reviews_catalog") {
        assert.equal(options?.signal, controller.signal)
        return { content: [], structuredContent: { repositories } }
      }
      if (request.name === "reviews_list") {
        assert.equal(options?.signal, controller.signal)
        return { content: [], structuredContent: { reviews: [{ repositoryId: "repo", identity }] } }
      }
      if (request.name === "reviews_pull_request_detail") {
        assert.equal(options?.signal, controller.signal)
        return { content: [], structuredContent: { repositoryId: "repo", repositoryName: "Repository", details } }
      }
      assert.equal(options?.signal, controller.signal)
      return { content: [], structuredContent: summary }
    },
  }, "workspace-a", true)
  assert.deepEqual(await gateway.readReviewCatalog(controller.signal), [{ ...repositories[0], pullRequests: [summary] }])
  assert.deepEqual(await gateway.reviewPullRequest("repo", identity, controller.signal), summary)
  const detail = await gateway.readPullRequestDetail("repo", identity, controller.signal)
  assert.equal(detail.repositoryId, "repo")
  assert.equal(detail.details.commentCount, 4)
  assert.deepEqual(requests, [
    { name: "reviews_catalog", arguments: { workspaceId: "workspace-a" } },
    { name: "reviews_list", arguments: { workspaceId: "workspace-a" } },
    { name: "reviews_pull_request_review", arguments: { workspaceId: "workspace-a", repositoryId: "repo", identity } },
    { name: "reviews_pull_request_detail", arguments: { workspaceId: "workspace-a", repositoryId: "repo", identity } },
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

test("only HTTP and HTTPS destinations are passed to the MCP host", async () => {
  const calls: unknown[] = []
  const gateway = createMcpWorkspaceGateway({
    async callServerTool() { throw new Error("Unexpected server tool.") },
    async openLink(request) {
      calls.push(request)
      return {}
    },
  })
  for (const url of ["javascript:alert(1)", "JaVaScRiPt:alert(1)", "data:text/html,hello", "file:///C:/notes.txt", "vscode://open", "/relative", "#settings", ""])
    await assert.rejects(gateway.openExternalLink(url), /Only HTTP and HTTPS/)
  await gateway.openExternalLink("http://example.com/report")
  assert.deepEqual(calls, [{ url: "http://example.com/report" }])
})

test("repository changes use repository tools and pass the list endpoints to the selected patch", async () => {
  const calls: [unknown, AbortSignal | undefined][] = []
  const file = { path: "both.txt", layer: "staged", status: "M" } as const
  const list = { branch: "feature", headCommit: "head", baseRef: null, baseCommit: null, comparison: "workingTree" as const, commit: null, files: [file] }
  const patch = { state: "text", text: "+staged\n", window: { offset: 0, length: 8, totalLength: 8, nextOffset: null, truncation: null } }
  const gateway = createMcpWorkspaceGateway({
    async callServerTool(request, options) {
      calls.push([request, options?.signal])
      return { content: [], structuredContent: request.name.endsWith("_list") ? list : patch }
    },
    async openLink() { return {} },
  }, "workspace")
  const { signal } = new AbortController()

  assert.deepEqual(await gateway.listRepositoryChanges("repo", "workingTree", signal), list)
  assert.deepEqual(await gateway.readRepositoryPatch("repo", file, list, signal), { state: "text", text: "+staged\n" })
  assert.deepEqual(calls, [
    [{ name: "repository_changes_list", arguments: { workspaceId: "workspace", repositoryId: "repo", comparison: "workingTree" } }, signal],
    [{ name: "repository_changes_patch", arguments: { workspaceId: "workspace", repositoryId: "repo", layer: "staged", path: "both.txt", headCommit: "head", baseCommit: null, comparison: "workingTree", commit: null, limit: 50000, offset: 0 } }, signal],
  ])
})

test("a patch the server returns in parts is read on from nextOffset and joined into the whole patch", async () => {
  const offsets: unknown[] = []
  const file = { path: "long.txt", layer: "unstaged", status: "M" } as const
  const list = { branch: "feature", headCommit: "head", baseRef: null, baseCommit: null, comparison: "workingTree" as const, commit: null, files: [file] }
  const parts = new Map([
    [0, { state: "text", text: "first\n", window: { offset: 0, length: 6, totalLength: 13, nextOffset: 6, truncation: "cut" } }],
    [6, { state: "text", text: "second\n", window: { offset: 6, length: 7, totalLength: 13, nextOffset: null, truncation: null } }],
  ])
  const gateway = createMcpWorkspaceGateway({
    async callServerTool(request) {
      const offset = (request.arguments as { offset: number }).offset
      offsets.push(offset)
      return { content: [], structuredContent: parts.get(offset) }
    },
    async openLink() { return {} },
  }, "workspace")

  assert.deepEqual(await gateway.readRepositoryPatch("repo", file, list), { state: "text", text: "first\nsecond\n" })
  assert.deepEqual(offsets, [0, 6])
})

test("a patch that changes between two parts is refused instead of joined", async () => {
  const file = { path: "long.txt", layer: "unstaged", status: "M" } as const
  const list = { branch: "feature", headCommit: "head", baseRef: null, baseCommit: null, comparison: "workingTree" as const, commit: null, files: [file] }
  const parts = new Map([
    [0, { state: "text", text: "first\n", window: { offset: 0, length: 6, totalLength: 13, nextOffset: 6, truncation: "cut" } }],
    [6, { state: "text", text: "changed\n", window: { offset: 6, length: 8, totalLength: 14, nextOffset: null, truncation: null } }],
  ])
  const gateway = createMcpWorkspaceGateway({
    async callServerTool(request) {
      return { content: [], structuredContent: parts.get((request.arguments as { offset: number }).offset) }
    },
    async openLink() { return {} },
  }, "workspace")

  await assert.rejects(gateway.readRepositoryPatch("repo", file, list), /The file changed while its patch was read/)
})

test("Workspace alone does not call Reviews catalog or membership tools", async () => {
  const requests: string[] = []
  const gateway = createMcpWorkspaceGateway({
    async openLink() { return {} },
    async callServerTool(request) {
      requests.push(request.name)
      throw new Error("A disabled module must not be called.")
    },
  }, "workspace-a", false)
  await assert.rejects(gateway.readReviewCatalog(), /Enable the Reviews module/)
  assert.deepEqual(requests, [])
})

test("an unavailable Reviews membership read preserves provider browsing and exposes a separate review error", async () => {
  const repositories = [{ workspaceName: "Workspace", repositoryName: "Repository", shortName: null, checkoutPath: null, repositoryId: "repo", loadError: null, pullRequests: [{
    identity: { repository: { provider: "ado", organization: "team", nativeRepositoryId: "native" }, reference: "number:42" },
    number: 42, externalReference: null, title: null, createdBy: null, description: null, status: null, isDraft: null, webUrl: null,
    observedAtUtc: "2026-11-12T10:00:00Z", isLocal: false,
  }] }]
  const gateway = createMcpWorkspaceGateway({
    async openLink() { return {} },
    async callServerTool(request) {
      if (request.name === "reviews_catalog")
        return { content: [], structuredContent: { repositories } }
      assert.equal(request.name, "reviews_list")
      return { isError: true, content: [{ type: "text", text: "Reviews access is not authorized." }] }
    },
  }, "workspace-a", true)
  const catalog = await gateway.readReviewCatalog()
  assert.equal(catalog.length, 1)
  assert.equal(catalog[0].pullRequests.length, 1)
  assert.equal(catalog[0].pullRequests[0].isLocal, false)
  assert.equal(catalog[0].reviewError, "Reviews access is not authorized.")
})

test("cancelling an optional membership read still cancels the catalog operation", async () => {
  const controller = new AbortController()
  const gateway = createMcpWorkspaceGateway({
    async openLink() { return {} },
    async callServerTool(request) {
      if (request.name === "reviews_catalog")
        return { content: [], structuredContent: { repositories: [] } }
      controller.abort()
      throw new DOMException("Cancelled", "AbortError")
    },
  }, "workspace-a", true)
  await assert.rejects(gateway.readReviewCatalog(controller.signal), { name: "AbortError" })
})

test("selected commit comparisons and suggestions preserve repository scope and cancellation", async () => {
  const calls: [unknown, AbortSignal | undefined][] = []
  const controller = new AbortController()
  const file = { path: "src/file.ts", layer: "committed", status: "M" } as const
  const changes = { branch: "feature", headCommit: "head", baseRef: "base", baseCommit: "base", comparison: "againstCommit" as const, commit: "base", files: [file] }
  const commits = [{ sha: "base", shortSha: "base", subject: "Change", author: "Author", committedAt: "2026-01-01T00:00:00Z" }]
  const gateway = createMcpWorkspaceGateway({
    async openLink() { return {} },
    async callServerTool(request, options) {
      calls.push([request, options?.signal])
      return { content: [], structuredContent: request.name === "repository_commits_list" ? { commits }
        : request.name === "repository_changes_patch" ? { state: "empty", text: null, window: null } : changes }
    },
  }, "workspace")
  assert.deepEqual(await gateway.listRepositoryCommits("repo", "Change", controller.signal), commits)
  assert.deepEqual(await gateway.listRepositoryChanges("repo", "againstCommit", controller.signal, "base"), changes)
  await gateway.readRepositoryPatch("repo", file, changes, controller.signal)
  assert.deepEqual(calls, [
    [{ name: "repository_commits_list", arguments: { workspaceId: "workspace", repositoryId: "repo", query: "Change" } }, controller.signal],
    [{ name: "repository_changes_list", arguments: { workspaceId: "workspace", repositoryId: "repo", comparison: "againstCommit", commit: "base" } }, controller.signal],
    [{ name: "repository_changes_patch", arguments: { workspaceId: "workspace", repositoryId: "repo", layer: "committed", path: "src/file.ts", headCommit: "head", baseCommit: "base", comparison: "againstCommit", commit: "base", limit: 50000, offset: 0 } }, controller.signal],
  ])
})


test("review overview continuations detail reads and explicit verdicts preserve scope and cancellation", async () => {
  const controller = new AbortController()
  const requests: unknown[] = []
  const receipt = { flagId: "flag", verdict: "Accepted", findingId: "finding", decidedBy: "Reviewer", decidedAt: "2026-11-12T10:00:00Z" }
  const revision = { id: "revision", repositoryKey: "REPO", title: "Concern", description: "Consequence", severity: "High" }
  const evidence = { ...revision,
    evidence: { reporter: null, claimAssessment: null, codeExcerpts: null, chainOfEvents: null, reproduction: null, citations: null },
    presentation: { primaryCodeExcerptId: null, claimRationale: null, likelihood: null } }
  const record = { scope: { repositoryId: "repository", repositoryName: null, pullRequest: null }, revision: { ...revision, reporter: null } }
  const raisedBy = { name: "Raiser", raisedAt: "2026-11-12T09:00:00Z", flagDisplayId: "FLG-1" }
  const finding = { summary: { ...record, id: "finding", displayId: "FND-1", initialRevisionId: "revision", sourceFlagId: "flag", raisedBy,
    createdAt: "2026-11-12T10:00:00Z", updatedAt: "2026-11-12T10:00:00Z", hasPostedComment: false },
    initialRevision: evidence, currentRevision: evidence, comments: [], issues: [] }
  const commit = "4f8a2c17cfc14e1dad44cf103ebc2edc19c74207"
  const source = { branch: "feature/retry", commit, commitUrl: `https://github.com/billing/queue/commit/${commit}` }
  const flag = { summary: { ...record, id: "flag", displayId: "FLG-1", status: "Accepted", raisedBy, source, decision: receipt }, revision: evidence }
  const snapshot = { findings: { items: [], nextCursor: null }, flags: { items: [flag.summary], nextCursor: 42 } }
  const gateway = createMcpWorkspaceGateway({
    async openLink() { throw new Error("Unexpected link") },
    async callServerTool(request, options) {
      requests.push(request)
      if (request.name !== "workspace_flag_decide") assert.equal(options?.signal, controller.signal)
      return { content: [], structuredContent: request.name === "workspace_findings_list" ? snapshot : request.name === "workspace_flag_decide" ? receipt
        : request.name === "reviews_finding_detail" ? finding : flag }
    },
  }, "workspace", true)
  assert.deepEqual(await gateway.readReviewOverview({ pageSize: 2, findingCursor: 0, flagCursor: 50 }, controller.signal), snapshot)
  assert.deepEqual(await gateway.readFindingDetail("finding", controller.signal), finding)
  assert.deepEqual(await gateway.readFlagDetail("flag", controller.signal), flag)
  assert.deepEqual(await gateway.decideFlag("flag", "Accepted", "reviewed-revision"), receipt)
  assert.deepEqual(requests, [
    { name: "workspace_findings_list", arguments: { workspaceId: "workspace", pageSize: 2, findingCursor: 0, flagCursor: 50 } },
    { name: "reviews_finding_detail", arguments: { workspaceId: "workspace", findingId: "finding" } },
    { name: "reviews_flag_detail", arguments: { workspaceId: "workspace", flagId: "flag" } },
    { name: "workspace_flag_decide", arguments: { workspaceId: "workspace", flagId: "flag", verdict: "Accepted", expectedRevisionId: "reviewed-revision" } },
  ])
})

test("context linking keeps host identities explicit and distinguishes thread overrides from project defaults", async () => {
  const calls: unknown[] = []
  const context = { authority: "client/account", threadId: "chat", projectId: "project" }
  const selection = { workspaceId: "workspace", source: "project", context }
  const controller = new AbortController()
  const gateway = createMcpWorkspaceGateway({
    callServerTool: async (request, options) => {
      calls.push([request, options?.signal])
      return { content: [], structuredContent: selection }
    },
    openLink: async () => ({}),
  }, "workspace")
  assert.deepEqual(await gateway.resolveWorkspaceContext(context, controller.signal), selection)
  await gateway.linkWorkspaceContext("other", context, "thread", controller.signal)
  await gateway.linkWorkspaceContext("other", context, "project", controller.signal)
  await gateway.linkWorkspaceContext("other", context, "thread", controller.signal, true)
  await gateway.unlinkWorkspaceContext(context, "thread", controller.signal)
  assert.deepEqual(calls, [
    [{ name: "workspace_context_resolve", arguments: { context } }, controller.signal],
    [{ name: "workspace_context_link_app", arguments: { workspaceId: "other", context, scope: "thread" } }, controller.signal],
    [{ name: "workspace_context_link_app", arguments: { workspaceId: "other", context, scope: "project" } }, controller.signal],
    [{ name: "workspace_context_link_app", arguments: { workspaceId: "other", context, scope: "thread", confirmed: true } }, controller.signal],
    [{ name: "workspace_context_unlink", arguments: { context, scope: "thread" } }, controller.signal],
  ])
})

test("Finding comment publication forwards exact text placement operation key workspace scope and cancellation", async () => {
  const signal = new AbortController().signal
  const requests: unknown[] = []
  const command = { findingId: "finding", revisionId: "revision", operationKey: "stable-operation", body: "Exact **text**\r\n\r\nEvidence.",
    placement: { path: "src/file.cs", startLine: 3, endLine: 5, sourceRevision: "head" } }
  const receipt = { ...command, status: "Posted", comment: {
    pullRequest: { repository: { provider: "github", organization: "https://github.com/acme", nativeRepositoryId: "42" }, reference: "number:7" },
    kind: "File", commentId: "17", threadId: null,
  }, message: null, postedAt: "2026-11-14T10:00:00Z" }
  const gateway = createMcpWorkspaceGateway({
    async openLink() { throw new Error("Unexpected link") },
    async callServerTool(request, options) { requests.push(request); assert.equal(options?.signal, signal); return { content: [], structuredContent: receipt } },
  }, "workspace", true)
  assert.deepEqual(await gateway.postFindingComment(command, signal), receipt)
  assert.deepEqual(requests, [{ name: "reviews_finding_comment_post", arguments: { workspaceId: "workspace", ...command } }])
})

test("opening an issue reads its target and forwards exact title text key confirmed visibility workspace scope and cancellation", async () => {
  const signal = new AbortController().signal
  const requests: unknown[] = []
  const command = { findingId: "finding", revisionId: "revision", operationKey: "stable-operation", title: "Exact title",
    body: "Exact **text**\r\n\r\nEvidence.", confirmedVisibility: "Internal" as const }
  const target = { repositoryName: "repo", webUrl: "https://github.com/acme/repo", visibility: "Internal", acceptsIssues: true }
  const receipt = { ...command, status: "Opened", issue: { repository: { provider: "github", organization: "https://github.com/acme", nativeRepositoryId: "42" },
    number: 55, issueId: "6430608264", webUrl: "https://github.com/acme/repo/issues/55" }, message: null, openedAt: "2026-11-16T12:00:00Z" }
  const gateway = createMcpWorkspaceGateway({
    async openLink() { throw new Error("Unexpected link") },
    async callServerTool(request, options) {
      requests.push(request)
      assert.equal(options?.signal, signal)
      return { content: [], structuredContent: request.name === "reviews_finding_issue_target" ? target : receipt }
    },
  }, "workspace", true)
  assert.deepEqual(await gateway.readFindingIssueTarget("finding", signal), target)
  assert.deepEqual(await gateway.openFindingIssue(command, signal), receipt)
  assert.deepEqual(requests, [
    { name: "reviews_finding_issue_target", arguments: { workspaceId: "workspace", findingId: "finding" } },
    { name: "reviews_finding_issue_open", arguments: { workspaceId: "workspace", ...command } },
  ])
})

for (const [message, writeOutcome, definite] of [
  ["The Flag evidence changed.", "Rejected", true],
  ["MOD102: The decision outcome is uncertain.", "Unknown", false],
  ["An error occurred invoking the tool.", undefined, false],
] as const) {
  test("decision failures preserve whether the server acknowledged rejection: " + message, async () => {
    const gateway = createMcpWorkspaceGateway({
      async openLink() { throw new Error("Unexpected link") },
      async callServerTool() { return { isError: true, content: [{ type: "text", text: message }],
        ...(writeOutcome ? { _meta: { "epic/writeOutcome": writeOutcome } } : {}) } },
    }, "workspace")
    await assert.rejects(gateway.decideFlag("flag", "Accepted", "reviewed-revision"), error => {
      assert.equal(error instanceof ReviewDecisionRejected, definite)
      assert.equal((error as Error).message, message)
      return true
    })
  })
}

test("only definite comment write failures expose a rejection to the composer", async () => {
  for (const writeOutcome of ["Rejected", "Unknown", undefined]) {
    const gateway = createMcpWorkspaceGateway({
      async openLink() { throw new Error("Unexpected link") },
      async callServerTool() {
        return { isError: true, content: [{ type: "text", text: "Permission denied." }], ...(writeOutcome ? { _meta: { "epic/writeOutcome": writeOutcome } } : {}) }
      },
    }, "workspace")
    await assert.rejects(gateway.postFindingComment({
      operationKey: "operation", findingId: "finding", revisionId: "revision", body: "Comment", placement: null,
    }), (error: Error) => {
      assert.equal(error.message, "Permission denied.")
      assert.equal(error instanceof ReviewWriteRejected, writeOutcome === "Rejected")
      return true
    })
  }
})

test("a write outcome in structured content is not read, because that content belongs to the tool's output schema", async () => {
  const gateway = createMcpWorkspaceGateway({
    async openLink() { throw new Error("Unexpected link") },
    async callServerTool() {
      return { isError: true, content: [{ type: "text", text: "The Flag evidence changed." }], structuredContent: { writeOutcome: "Rejected" } }
    },
  }, "workspace")
  await assert.rejects(gateway.decideFlag("flag", "Accepted", "reviewed-revision"), error => {
    assert.equal(error instanceof ReviewDecisionRejected, false)
    return true
  })
})

test("a lost decision transport response remains uncertain", async () => {
  const failure = new Error("Connection lost")
  const gateway = createMcpWorkspaceGateway({
    async openLink() { throw new Error("Unexpected link") },
    async callServerTool() { throw failure },
  }, "workspace")
  await assert.rejects(gateway.decideFlag("flag", "Accepted", "reviewed-revision"), error => {
    assert.equal(error, failure)
    assert.equal(error instanceof ReviewDecisionRejected, false)
    return true
  })
})
