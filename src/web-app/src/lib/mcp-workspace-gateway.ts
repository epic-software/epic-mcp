import { openProviderLink } from "./mcp-link.ts"
import { parseToolResult, PayloadMismatch, writeOutcome, type Parser, type WriteOutcome } from "@epic/web-ui/payload"
import { readMcpTool } from "./mcp-read.ts"
import { ReviewDecisionRejected, ReviewWriteRejected } from "./review-gateway.ts"
import { mergeReviewMembership } from "./review-membership.ts"
import {
  findingCommentReceipt, findingDetail, findingIssueReceipt, findingIssueTarget, flagDecisionReceipt, flagDetail, reviewSnapshot,
} from "./review-payloads.ts"
import {
  pullRequestDetail, pullRequestSummary, repositoryChangeList, repositoryCommits, repositoryFolderListing, repositoryPatch,
  reviewCatalog, reviewMembership, settingsPages, settingsValues, workspaceContextSelection, workspaceIdentity,
} from "./workspace-payloads.ts"
import type { App } from "@modelcontextprotocol/ext-apps"
import type { WorkspaceGateway } from "./workspace-gateway.ts"
import type { WorkspaceSetupGateway } from "./workspace-entry.ts"


type WriteFailure = (message: string, outcome?: WriteOutcome) => Error

// The largest part the server returns in one call, so a patch takes as few calls as the server allows.
const patchPartLimit = 50000

const reviewWriteError: WriteFailure = (message, outcome) => outcome === "Rejected" ? new ReviewWriteRejected(message) : new Error(message)

export function createMcpWorkspaceGateway(app: Pick<App, "callServerTool" | "openLink">, workspaceId?: string, reviewsAvailable = false): WorkspaceGateway & WorkspaceSetupGateway {
  // The parser is the only way server data gets its type: a result of another shape fails here, by name,
  // instead of somewhere in a component.
  async function call<T>(operation: string, args: Record<string, unknown>, parse: Parser<T>, signal?: AbortSignal,
    failure: WriteFailure = message => new Error(message)): Promise<T> {
    const result = await app.callServerTool({ name: operation, arguments: args }, { signal })
    if (result.isError) {
      const message = result.content.find((block) => block.type === "text")
      throw failure(message?.text || "Unable to complete the Workspace operation.", writeOutcome(result))
    }
    if (!result.structuredContent) throw new Error("The Epic server returned no Workspace data.")
    return parseToolResult(operation, parse, result.structuredContent)
  }

  function scoped<T>(operation: string, args: Record<string, unknown>, parse: Parser<T>, signal?: AbortSignal, failure?: WriteFailure) {
    if (!workspaceId) return Promise.reject(new Error("Select a workspace first."))
    return call(operation, { workspaceId, ...args }, parse, signal, failure)
  }

  return {
    openExternalLink: url => openProviderLink(app, url),
    // The view asks the person in its own dialog, so it links through the app-only variant that a model is never offered.
    linkWorkspaceContext: (workspaceId, context, scope, signal, confirmed) => call("workspace_context_link_app", { workspaceId, context, scope, ...(confirmed ? { confirmed: true } : {}) }, workspaceContextSelection, signal),
    unlinkWorkspaceContext: (context, scope, signal) => call("workspace_context_unlink", { context, scope }, workspaceContextSelection, signal),
    resolveWorkspaceContext: (context, signal) => call("workspace_context_resolve", { context }, workspaceContextSelection, signal),
    browseFolders: (path, signal) => call("workspace_browse_folders", path === undefined ? {} : { path }, repositoryFolderListing, signal),
    launchWorkspace: (draftId, name, repositories) => call("workspace_launch", { draftId, name, repositories }, workspaceIdentity),
    decideFlag: (flagId, verdict, expectedRevisionId, signal) => scoped("workspace_flag_decide", { flagId, verdict, expectedRevisionId }, flagDecisionReceipt, signal,
      (message, outcome) => outcome === "Rejected" ? new ReviewDecisionRejected(message) : new Error(message)),
    postFindingComment: (command, signal) => scoped("reviews_finding_comment_post", { ...command }, findingCommentReceipt, signal, reviewWriteError),
    readFindingIssueTarget: (findingId, signal) => scoped("reviews_finding_issue_target", { findingId }, findingIssueTarget, signal),
    openFindingIssue: (command, signal) => scoped("reviews_finding_issue_open", { ...command }, findingIssueReceipt, signal, reviewWriteError),
    readReviewOverview: (continuation = {}, signal) => scoped("workspace_findings_list", { ...continuation }, reviewSnapshot, signal),
    readFindingDetail: (findingId, signal) => {
      if (!workspaceId) return Promise.reject(new Error("Select a workspace first."))
      return readMcpTool(app, { name: "reviews_finding_detail", arguments: { workspaceId, findingId } }, (value, path) => {
        const detail = findingDetail(value, path)
        if (detail.summary.id !== findingId) throw new PayloadMismatch("summary.id must match the requested Finding")
        return detail
      }, signal)
    },
    readFlagDetail: (flagId, signal) => scoped("reviews_flag_detail", { flagId }, flagDetail, signal),
    readReviewCatalog: async (signal) => {
      if (!reviewsAvailable) throw new Error("Enable the Reviews module to browse pull requests.")
      const [catalog, membership] = await Promise.all([
        scoped("reviews_catalog", {}, reviewCatalog, signal),
        scoped("reviews_list", {}, reviewMembership, signal).then(
          result => ({ reviews: result.reviews, reviewError: undefined }),
          error => {
            if (signal?.aborted) throw error
            return { reviews: [], reviewError: error instanceof Error ? error.message : "Could not load review status." }
          },
        ),
      ])
      const repositories = mergeReviewMembership(catalog.repositories, membership.reviews)
      return membership.reviewError ? repositories.map(repository => ({ ...repository, reviewError: membership.reviewError })) : repositories
    },
    listRepositoryChanges: (repositoryId, comparison, signal, commit) => scoped("repository_changes_list", { repositoryId, comparison, ...(commit ? { commit } : {}) }, repositoryChangeList, signal),
    listRepositoryCommits: async (repositoryId, query, signal) =>
      (await scoped("repository_commits_list", { repositoryId, ...(query ? { query } : {}) }, repositoryCommits, signal)).commits,
    readRepositoryPatch: async (repositoryId, { layer, path }, { headCommit, baseCommit, comparison, commit }, signal) => {
      // The server returns a long patch in parts; the page shows the whole patch, so the parts are joined here.
      const args = { repositoryId, layer, path, headCommit, baseCommit, comparison, commit, limit: patchPartLimit }
      const first = await scoped("repository_changes_patch", { ...args, offset: 0 }, repositoryPatch, signal)
      if (first.state !== "text") return first
      let text = first.text
      let next = first.window.nextOffset
      while (next !== null) {
        const part = await scoped("repository_changes_patch", { ...args, offset: next }, repositoryPatch, signal)
        // A patch of the working tree can change between two parts; never join parts of two different patches.
        if (part.state !== "text" || part.window.offset !== next || part.window.totalLength !== first.window.totalLength
          || (part.window.nextOffset !== null && part.window.nextOffset <= next))
          throw new Error("The file changed while its patch was read. Select the file again.")
        text += part.text
        next = part.window.nextOffset
      }
      return { state: "text", text }
    },
    reviewPullRequest: (repositoryId, identity, signal) => scoped("reviews_pull_request_review", { repositoryId, identity }, pullRequestSummary, signal),
    readPullRequestDetail: (repositoryId, identity, signal) => scoped("reviews_pull_request_detail", { repositoryId, identity }, pullRequestDetail, signal),
    listSettingsPages: async (signal) => (await call("settings_pages_list", {}, settingsPages, signal)).pages,
    getSettingsPage: (pageId, signal) => call("settings_page_get", { pageId }, settingsValues, signal),
    saveSettingsPage: (pageId, values, signal) => call("settings_page_save", { pageId, values }, settingsValues, signal),
  }
}
