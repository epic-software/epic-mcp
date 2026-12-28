import assert from "node:assert/strict"
import { test } from "node:test"

import { createMcpWorkspaceGateway } from "./workspace-test-gateway.ts"
import { ToolError } from "@epic/web-ui/tools"
import { ReviewDecisionRejected, ReviewWriteRejected } from "../src/features/reviews/review-gateway.ts"

// Complete results as the server sends them: null members are written, never left out.
const identity = { repository: { provider: "github", organization: "acme", nativeRepositoryId: "42" }, reference: "number:7" }
const scope = { repositoryId: "repository", repositoryName: "Repository",
  pullRequest: { number: 7, url: null, branch: "feature/retry", observedAtUtc: null } }
const revision = { id: "revision", repositoryKey: "REPO", title: "Concern", description: "Consequence", severity: "High", reporter: null }
const raisedBy = { name: "Raiser", raisedAt: "2026-11-12T10:00:00Z", flagDisplayId: "FLG-1" }
const decision = { flagId: "flag", verdict: "Accepted", findingId: "finding", decidedBy: "Reviewer", decidedAt: "2026-11-12T11:00:00Z" }
const flag = { id: "flag", displayId: "FLG-1", scope, revision, status: "Raised", raisedBy,
  source: { branch: null, commit: "4f8a2c17cfc14e1dad44cf103ebc2edc19c74207", commitUrl: null }, decision: null }
const finding = { id: "finding", displayId: "FND-1", scope, revision, initialRevisionId: "revision", sourceFlagId: "flag",
  raisedBy, createdAt: "2026-11-12T11:00:00Z", updatedAt: "2026-11-12T11:00:00Z", hasPostedComment: false }
const excerpt = { id: "excerpt", repositoryKey: "REPO", path: "src/retry.cs", sourceLines: "3-5", startLine: 3, text: "retry()",
  commit: "4f8a2c1", highlightedRanges: [{ startLine: 3, endLine: 4 }] }
const observation = { id: "observation", revisionRepositoryKey: "REPO", revisionId: "revision", sourceRepositoryKey: "REPO",
  sourceCommit: "4f8a2c1", outcome: "Verified", location: { repositoryKey: "REPO", commit: "4f8a2c1", path: "src/retry.cs", sourceLines: null },
  recordedAt: null, reproductionDate: null, suppliedAuthority: null, preconditions: null, scope: null }
const evidenceRevision = { id: "revision", repositoryKey: "REPO", title: "Concern", description: "Consequence", severity: "High",
  evidence: { reporter: { displayName: "Reporter", initials: null, externalSubject: null }, claimAssessment: null, codeExcerpts: [excerpt],
    chainOfEvents: [{ description: "Retry drops the payload.", codeExcerptId: "excerpt" }],
    reproduction: { plan: "Retry a stored job.", runs: [{ outcome: "Reproduced", suppliedBy: null, output: null }], verification: [observation] },
    citations: [{ reference: "Queue documentation", description: null, captures: [{ passage: "Retries keep input.", suppliedBy: null }] }] },
  presentation: { primaryCodeExcerptId: "excerpt", claimRationale: null, likelihood: null } }
const comment = { findingId: "finding", revisionId: "revision", operationKey: "comment-key", body: "Text",
  placement: { path: "src/retry.cs", startLine: 3, endLine: 5, sourceRevision: "4f8a2c1" }, status: "Posted",
  comment: { pullRequest: identity, kind: "File", commentId: "17", threadId: null }, message: null, postedAt: "2026-11-14T10:00:00Z" }
const issue = { findingId: "finding", revisionId: "revision", operationKey: "issue-key", title: "Title", body: "Text",
  confirmedVisibility: "Private", status: "Opened",
  issue: { repository: identity.repository, number: 55, issueId: "6430608264", webUrl: "https://github.com/acme/repo/issues/55" },
  message: null, openedAt: "2026-11-16T12:00:00Z", repositoryUrl: null }
const pull = { identity, number: 7, externalReference: null, title: "Retry", createdBy: null, description: null, status: "active",
  isDraft: false, webUrl: null, observedAtUtc: "2026-11-12T10:00:00Z", isLocal: false }
const catalogEntry = { workspaceName: "Workspace", repositoryName: "Repository", shortName: null, checkoutPath: null,
  repositoryId: "repository", loadError: null, pullRequests: [pull] }

const activityHead = "4f8a2c17cfc14e1dad44cf103ebc2edc19c74207"
const valid: Record<string, unknown> = {
  reviews_findings_list: { findings: { items: [finding], nextCursor: null }, flags: { items: [flag], nextCursor: 50 } },
  reviews_flag_decide: decision,
  reviews_finding_detail: { summary: finding, initialRevision: evidenceRevision, currentRevision: evidenceRevision, comments: [comment], issues: [issue] },
  reviews_flag_detail: { summary: { ...flag, status: "Accepted", decision }, revision: evidenceRevision },
  reviews_finding_comment_post: comment,
  reviews_finding_issue_target: { repositoryName: "acme/repo", webUrl: "https://github.com/acme/repo", visibility: "Internal", acceptsIssues: true, nativeRepositoryId: "42" },
  reviews_finding_issue_open: issue,
  reviews_catalog: { repositories: [{ ...catalogEntry, reviewError: "Untrusted error from the catalog" }] },
  reviews_list: { reviews: [{ repositoryId: "repository", identity }] },
  reviews_pull_request_review: { ...pull, isLocal: true },
  reviews_pull_request_detail: { repositoryId: "repository", repositoryName: "Repository", details: {
    summary: pull, createdBy: "Author", sourceBranch: "feature/retry", targetBranch: "main", description: null, mergeStatus: "succeeded",
    requiredApprovals: null, activeThreads: 1, resolvedThreads: 2, commentCount: 3,
    commits: [{ id: "4f8a2c1", author: "Author", comment: "Retry" }],
    changes: [{ path: "src/retry.cs", changeType: "edit", addedLines: 1, modifiedLines: null, removedLines: null, webUrl: null, originalPath: null }],
    reviewers: [{ displayName: "Reviewer", isRequired: null, vote: 10 }],
    policies: [{ name: "Build", status: "approved", isBlocking: true, note: null }] } },
  repository_changes_list: { branch: "feature", headCommit: "head", baseRef: null, baseCommit: null, comparison: "workingTree", commit: null,
    files: [{ layer: "staged", status: "M", path: "src/retry.cs", oldPath: null }] },
  repository_changes_patch: { state: "binary", text: null },
  repository_commits_list: { commits: [{ sha: "4f8a2c17", shortSha: "4f8a2c1", subject: "Retry", author: "Author", committedAt: "2026-01-01T00:00:00+01:00" }] },
  repository_main_activity: { baseRef: "origin/main", commits: [{
    sha: activityHead, shortSha: "4f8a2c1", subject: "Retry", author: "Author", committedAt: "2026-01-01T00:00:00+01:00",
  }] },
  repository_main_activity_links: { localOnly: false, incomplete: false, links: {
    [activityHead]: { commitUrl: `https://github.com/team/repository/commit/${activityHead}`,
      pullRequestNumber: 7, pullRequestUrl: "https://github.com/team/repository/pull/7" },
  } },
  settings_pages_list: { pages: [{ id: "connector.ado", title: "Azure DevOps", readAction: "settings.read", saveAction: "settings.write",
    fields: [{ id: "url", label: "Organization URL", editor: "url", readOnly: false, maximumLength: null }], scope: "installation" },
  { id: "workspace.folder", title: "Workspace folder", readAction: "workspace.read", saveAction: "workspace.write",
    fields: [{ id: "folder", label: "Folder", editor: "folder", readOnly: false, maximumLength: 150 }], scope: "workspace" }] },
  settings_page_get: { url: null, style: "Short sentences.", configured: true },
  settings_page_save: { url: "https://dev.azure.com/acme", style: "", configured: false },
  workspace_context_link_app: { workspaceId: "workspace", source: "thread", context: { authority: "client", threadId: "chat", projectId: null },
    requiresConfirmation: true, requestedWorkspaceId: "other" },
  workspace_context_unlink: { workspaceId: "workspace", source: "project", context: { authority: "client", threadId: null, projectId: "project" } },
  workspace_browse_folders: { path: "C:\\Repositories", parent: null, folders: [{ name: "api", path: "C:\\Repositories\\api" }], truncated: false },
  workspace_launch: { id: "workspace", code: "WS", name: "Workspace", repositories: [{ id: "repository", name: "Repository", shortKey: "REPO" }] },
}

const context = { authority: "client", threadId: "chat", projectId: null }
const file = { path: "src/retry.cs", layer: "staged", status: "M" } as const
const changes = { branch: null, headCommit: null, baseRef: null, baseCommit: null, files: [file], comparison: "workingTree" as const, commit: null }
const commentCommand = { findingId: "finding", revisionId: "revision", operationKey: "comment-key", body: "Text", placement: null }
const issueCommand = { findingId: "finding", revisionId: "revision", operationKey: "issue-key", title: "Title", body: "Text", confirmedVisibility: "Private" as const, confirmedRepositoryId: "42" }

type Gateway = ReturnType<typeof createMcpWorkspaceGateway>
const operations: Record<string, (gateway: Gateway) => Promise<unknown>> = {
  reviews_findings_list: gateway => gateway.readReviewOverview(),
  reviews_flag_decide: gateway => gateway.decideFlag("flag", "Accepted", "revision"),
  reviews_finding_detail: gateway => gateway.readFindingDetail("finding"),
  reviews_flag_detail: gateway => gateway.readFlagDetail("flag"),
  reviews_finding_comment_post: gateway => gateway.postFindingComment(commentCommand),
  reviews_finding_issue_target: gateway => gateway.readFindingIssueTarget("finding"),
  reviews_finding_issue_open: gateway => gateway.openFindingIssue(issueCommand),
  reviews_catalog: gateway => gateway.readReviewCatalog(),
  reviews_pull_request_review: gateway => gateway.reviewPullRequest("repository", identity),
  reviews_pull_request_detail: gateway => gateway.readPullRequestDetail("repository", identity),
  repository_changes_list: gateway => gateway.listRepositoryChanges("repository", "workingTree"),
  repository_changes_patch: gateway => gateway.readRepositoryPatch("repository", file, changes),
  repository_commits_list: gateway => gateway.listRepositoryCommits("repository"),
  repository_main_activity: gateway => gateway.readMainActivity("repository"),
  repository_main_activity_links: gateway => gateway.readMainActivityLinks("repository", "origin/main", activityHead),
  settings_pages_list: gateway => gateway.listSettingsPages(),
  settings_page_get: gateway => gateway.getSettingsPage("connector.ado"),
  settings_page_save: gateway => gateway.saveSettingsPage("connector.ado", {}),
  workspace_context_link_app: gateway => gateway.linkWorkspaceContext("workspace", context, "thread"),
  workspace_context_unlink: gateway => gateway.unlinkWorkspaceContext(context, "thread"),
  workspace_browse_folders: gateway => gateway.browseFolders(),
  workspace_launch: gateway => gateway.launchWorkspace("draft", "Workspace", []),
}

function gatewayReturning(results: Record<string, unknown>) {
  return createMcpWorkspaceGateway({
    async openLink() { throw new Error("Unexpected link") },
    async callServerTool(request) {
      if (!(request.name in results)) throw new Error("Unexpected tool " + request.name)
      return { content: [], structuredContent: results[request.name] as Record<string, unknown> }
    },
  }, "workspace")
}

/** A copy of the valid result of one tool with one member replaced. The path uses dots, also for list positions. */
function damaged(operation: string, path: string, value: unknown) {
  // A JSON copy, because structuredClone would keep the two revisions of a Finding one shared object.
  const result = JSON.parse(JSON.stringify(valid[operation])) as Record<string, unknown>
  const keys = path.split(".")
  let target = result
  for (const key of keys.slice(0, -1)) target = target[key] as Record<string, unknown>
  if (value === undefined) delete target[keys.at(-1)!]
  else target[keys.at(-1)!] = value
  return result
}

test("every tool result the server sends today is accepted unchanged, including members the app does not declare", async () => {
  const gateway = gatewayReturning(valid)
  for (const [operation, read] of Object.entries(operations)) {
    const expected = operation === "settings_pages_list" ? (valid[operation] as { pages: unknown }).pages
      // The catalog read marks the pull requests that the membership read retains.
      : operation === "reviews_catalog" ? [{ ...catalogEntry, pullRequests: [{ ...pull, isLocal: true }] }]
      : operation === "repository_commits_list" ? (valid[operation] as { commits: unknown }).commits
      : valid[operation]
    assert.deepEqual(await read(gateway), expected, operation)
  }
})

const mismatches: [operation: string, path: string, value: unknown, message: RegExp][] = [
  ["reviews_findings_list", "flags.items.0.status", "Open", /reviews_findings_list: flags\.items\[0\]\.status must be one of Raised, Accepted, Dismissed, received "Open"/],
  ["reviews_findings_list", "findings.items.0.revision.severity", "Blocker", /findings\.items\[0\]\.revision\.severity must be one of Critical, High, Medium, Low/],
  ["reviews_findings_list", "findings.items", null, /findings\.items must be a list, received null/],
  ["reviews_findings_list", "flags.items.0.raisedBy", null, /flags\.items\[0\]\.raisedBy must be an object, received null/],
  ["reviews_findings_list", "flags.nextCursor", "50", /flags\.nextCursor must be a number, received "50"/],
  ["reviews_flag_decide", "findingId", null, /reviews_flag_decide: findingId must be text, received null/],
  ["reviews_flag_decide", "findingId", "", /reviews_flag_decide: findingId must be a nonblank Finding ID/],
  ["reviews_flag_detail", "summary.decision.findingId", null, /summary\.decision\.findingId must be text, received null/],
  ["reviews_flag_detail", "summary.decision.findingId", " \t", /summary\.decision\.findingId must be a nonblank Finding ID/],
  ["reviews_flag_decide", "verdict", "Deferred", /reviews_flag_decide: verdict must be one of Accepted, Dismissed/],
  ["reviews_finding_detail", "currentRevision.evidence", undefined, /reviews_finding_detail: currentRevision\.evidence must be an object, received nothing/],
  ["reviews_finding_detail", "currentRevision.evidence.codeExcerpts.0.highlightedRanges", null, /codeExcerpts\[0\]\.highlightedRanges must be a list/],
  ["reviews_finding_detail", "currentRevision.evidence.reproduction.runs.0.outcome", "Passed", /reproduction\.runs\[0\]\.outcome must be one of Reproduced/],
  ["reviews_finding_detail", "summary.id", "other", /reviews_finding_detail: summary\.id must match the requested Finding/],
  ["reviews_flag_detail", "summary.decision.verdict", "Raised", /reviews_flag_detail: summary\.decision\.verdict must be one of Accepted, Dismissed/],
  ["reviews_flag_detail", "revision.presentation", undefined, /revision\.presentation must be an object, received nothing/],
  ["reviews_finding_comment_post", "placement.startLine", "3", /reviews_finding_comment_post: placement\.startLine must be a number/],
  ["reviews_finding_issue_target", "visibility", "Secret", /reviews_finding_issue_target: visibility must be one of Private, Internal, Public/],
  ["reviews_finding_comment_post", "comment", null, /reviews_finding_comment_post: comment must be an object, received null/],
  ["reviews_finding_issue_open", "status", "Posted", /reviews_finding_issue_open: status must be one of Uncertain, Rejected, Opened/],
  ["reviews_catalog", "repositories.0.pullRequests", {}, /reviews_catalog: repositories\[0\]\.pullRequests must be a list, received an object/],
  ["reviews_pull_request_review", "identity.repository", "acme/repo", /reviews_pull_request_review: identity\.repository must be an object/],
  ["reviews_pull_request_detail", "details.commits", undefined, /reviews_pull_request_detail: details\.commits must be a list, received nothing/],
  ["reviews_pull_request_detail", "details.policies.0.isBlocking", "yes", /details\.policies\[0\]\.isBlocking must be true or false/],
  ["repository_changes_list", "files.0.layer", "stashed", /repository_changes_list: files\[0\]\.layer must be one of staged, unstaged, conflict, committed/],
  ["repository_changes_list", "comparison", "againstTag", /comparison must be one of workingTree, againstMain, previousCommit, againstCommit/],
  ["repository_changes_patch", "state", "image", /repository_changes_patch: state must be one of binary, conflict, tooLarge, empty, directory/],
  ["repository_commits_list", "commits.0.committedAt", 1767222000, /repository_commits_list: commits\[0\]\.committedAt must be text/],
  ["repository_main_activity", "commits.0.sha", undefined, /repository_main_activity: commits\[0\]\.sha must be text/],
  ["repository_main_activity_links", "localOnly", undefined, /repository_main_activity_links: localOnly must be true or false/],
  ["repository_main_activity_links", "incomplete", undefined, /repository_main_activity_links: incomplete must be true or false/],
  ["repository_main_activity_links", "links", [], /repository_main_activity_links: links must be an object/],
  ["repository_main_activity_links", `links.${activityHead}.pullRequestUrl`, 42, /repository_main_activity_links: links\.[a-f0-9]+\.pullRequestUrl must be text/],
  ["settings_pages_list", "pages.0.fields.0.editor", "password", /settings_pages_list: pages\[0\]\.fields\[0\]\.editor must be one of url, multiline, status, toggle, folder, received/],
  ["settings_pages_list", "pages.0.scope", undefined, /settings_pages_list: pages\[0\]\.scope must be one of installation, workspace, received nothing/],
  ["settings_pages_list", "pages.1.scope", "user", /settings_pages_list: pages\[1\]\.scope must be one of installation, workspace, received/],
  ["workspace_context_link_app", "context.authority", null, /workspace_context_link_app: context\.authority must be text, received null/],
  ["workspace_browse_folders", "folders", undefined, /workspace_browse_folders: folders must be a list, received nothing/],
  ["workspace_launch", "id", undefined, /workspace_launch: id must be text, received nothing/],
]

for (const [operation, path, value, message] of mismatches) {
  test(`a ${operation} result with a wrong ${path} is refused at the gateway with one error that names the member`, async () => {
    const gateway = gatewayReturning({ ...valid, [operation]: damaged(operation, path, value) })
    await assert.rejects(operations[operation](gateway), error => {
      assert.ok(error instanceof Error)
      assert.match(error.message, /^The Epic server returned unexpected data for /)
      assert.match(error.message, message)
      return true
    })
  })
}

test("a workspace_remember refusal or a result the view cannot read leaves a warning and fails nothing", async t => {
  const warnings = t.mock.method(console, "warn", () => {})
  // rememberWorkspace returns nothing, so the test lets the call and its handling settle.
  const settle = () => new Promise(resolve => setImmediate(resolve))
  const refusing = createMcpWorkspaceGateway({
    async openLink() { throw new Error("Unexpected link") },
    async callServerTool() {
      return { isError: true, content: [{ type: "text", text: "The workspace is not registered in this installation." }] }
    },
  }, "workspace")

  gatewayReturning({ workspace_remember: { workspaceId: "workspace" } }).rememberWorkspace("workspace", context)
  await settle()
  assert.equal(warnings.mock.callCount(), 0)

  gatewayReturning({ workspace_remember: { workspaceId: null } }).rememberWorkspace("workspace", context)
  await settle()
  refusing.rememberWorkspace("workspace", context)
  await settle()

  const [unreadable, refused] = warnings.mock.calls.map(call => call.arguments as [string, unknown])
  assert.equal(warnings.mock.callCount(), 2)
  assert.equal(unreadable[0], "Epic could not remember the opened workspace.")
  assert.ok(unreadable[1] instanceof Error)
  assert.match(unreadable[1].message, /workspace_remember: workspaceId must be text, received null/)
  assert.ok(refused[1] instanceof ToolError)
  assert.match(refused[1].message, /The workspace is not registered in this installation\./)
})

test("empty publication histories are valid", async () => {
  const detail = damaged("reviews_finding_detail", "comments", [])
  detail.issues = []
  assert.deepEqual(await operations.reviews_finding_detail(gatewayReturning({ reviews_finding_detail: detail })), detail)
})

const unreadableHistories = {
  comments: [["comments", undefined], ["comments", null], ["comments.0.status", "Sent"], ["comments.0.comment", null]],
  issues: [["issues", undefined], ["issues", {}], ["issues.0.issue.number", "55"], ["issues.0.issue", null]],
} satisfies Record<"comments" | "issues", [path: string, value: unknown][]>

for (const history of ["comments", "issues"] as const) {
  for (const [path, value] of unreadableHistories[history]) {
    test(`Finding evidence and the other history survive an unreadable ${path} (${JSON.stringify(value)})`, async () => {
      const operation = "reviews_finding_detail"
      const detail = damaged(operation, path, value)
      const actual = await operations[operation](gatewayReturning({ [operation]: detail }))
      assert.deepEqual(actual, { ...detail, [history]: [],
        publicationHistoryUnavailable: { comments: history === "comments", issues: history === "issues" } })
    })
  }
}

test("unreadable histories stay unavailable even when the response claims they are complete", async () => {
  const operation = "reviews_finding_detail"
  const detail = damaged(operation, "comments", undefined)
  const result = { ...detail, issues: null, publicationHistoryUnavailable: { comments: false, issues: false } }
  assert.deepEqual(await operations[operation](gatewayReturning({ [operation]: result })),
    { ...detail, comments: [], issues: [], publicationHistoryUnavailable: { comments: true, issues: true } })
})

test("complete histories ignore response-supplied availability and preserve unrelated extensions", async () => {
  const operation = "reviews_finding_detail"
  const detail = { summary: finding, initialRevision: evidenceRevision, currentRevision: evidenceRevision,
    comments: [comment], issues: [issue], extra: "future server field" }
  const result = { ...detail, publicationHistoryUnavailable: { comments: true, issues: true } }
  assert.deepEqual(await operations[operation](gatewayReturning({ [operation]: result })), detail)
})

test("an opened issue without its reference leaves the write outcome uncertain", async () => {
  const operation = "reviews_finding_issue_open"
  const opened = damaged(operation, "issue", null)
  await assert.rejects(operations[operation](gatewayReturning({ [operation]: opened })), error => {
    assert.ok(error instanceof Error)
    assert.equal(error instanceof ReviewWriteRejected, false)
    assert.match(error.message, /reviews_finding_issue_open: issue must be an object, received null/)
    return true
  })
  const uncertain = { ...opened, status: "Uncertain" }
  assert.deepEqual(await operations[operation](gatewayReturning({ [operation]: uncertain })), uncertain)
})

test("a tool result of the wrong kind is refused before any member is read", async () => {
  await assert.rejects(operations.repository_commits_list(gatewayReturning({ repository_commits_list: [] })),
    /repository_commits_list: the result must be an object, received a list/)
  await assert.rejects(operations.reviews_flag_detail(gatewayReturning({ reviews_flag_detail: [] })),
    /reviews_flag_detail: the result must be an object, received a list/)
})

test("settings values pass through as their owner wrote them, and only a result that is no object is refused", async () => {
  const values = { url: null, retries: 3, labels: ["bug"], proxy: { host: "localhost" }, configured: true }
  assert.deepEqual(await operations.settings_page_get(gatewayReturning({ settings_page_get: values })), values)
  assert.deepEqual(await operations.settings_page_save(gatewayReturning({ settings_page_save: values })), values)
  await assert.rejects(operations.settings_page_get(gatewayReturning({ settings_page_get: [] })),
    /settings_page_get: the result must be an object, received a list/)
})

test("a text patch must carry its text", async () => {
  const gateway = gatewayReturning({ repository_changes_patch: { state: "text", text: "+retry\n" } })
  assert.deepEqual(await operations.repository_changes_patch(gateway), { state: "text", text: "+retry\n" })
  await assert.rejects(operations.repository_changes_patch(gatewayReturning({ repository_changes_patch: { state: "text", text: null } })),
    /repository_changes_patch: text must be text, received null/)
})

test("an unreadable write result stays uncertain instead of counting as a rejection", async () => {
  for (const operation of ["reviews_flag_decide", "reviews_finding_issue_open", "reviews_finding_comment_post"]) {
    const gateway = gatewayReturning({ [operation]: { accepted: true } })
    await assert.rejects(operations[operation](gateway), error => {
      assert.equal(error instanceof ReviewWriteRejected, false, operation)
      assert.equal(error instanceof ReviewDecisionRejected, false, operation)
      return true
    })
  }
})

test("an unreadable membership result keeps provider browsing and reports a separate review error", async () => {
  const gateway = gatewayReturning({ ...valid, reviews_list: { reviews: [{ repositoryId: "repository" }] } })
  const [repository] = await gateway.readReviewCatalog()
  assert.equal(repository.pullRequests.length, 1)
  assert.match(repository.reviewError ?? "", /reviews_list: reviews\[0\]\.identity must be an object, received nothing/)
})

test("Finding detail rejects a successful reply for a different Finding", async () => {
  const result = damaged("reviews_finding_detail", "summary.id", "other-finding")
  await assert.rejects(operations.reviews_finding_detail(gatewayReturning({ reviews_finding_detail: result })),
    error => error instanceof ToolError && error.kind === "invalid-response" && error.message.includes("summary.id"))
})
