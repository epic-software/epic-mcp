import { externalHttpUrl } from "@epic/web-ui/links"
import { ReviewDecisionRejected, ReviewWriteRejected } from "./review-gateway.ts"
import { mergeReviewMembership, type PullRequestReviewReference } from "./review-membership.ts"
import type { App } from "@modelcontextprotocol/ext-apps"
import type { SettingsPageDefinition, WorkspaceGateway, WorkspaceIdentity, RepositoryReviewCatalog } from "./workspace-gateway.ts"

export async function openProviderLink(app: Pick<App, "openLink">, url: string) {
  const target = externalHttpUrl(url)
  if (!target) throw new Error("Only HTTP and HTTPS links can be opened.")
  const result = await app.openLink({ url: target })
  if (result.isError) throw new Error("The host could not open this link.")
}

export interface WorkspaceContext {
  authority: string
  threadId?: string | null
  projectId?: string | null
}

export interface WorkspaceContextSelection {
  workspaceId: string | null
  source: "thread" | "project" | null
  context: WorkspaceContext | null
  requiresConfirmation?: boolean
  requestedWorkspaceId?: string | null
}

export type WorkspaceEntry = ({ mode: "workspace" } | { mode: "setup"; firstWorkspace: boolean; draftId: string }) & {
  workspace?: WorkspaceIdentity
  workspaces: WorkspaceIdentity[]
  reviewsAvailable: boolean
  context?: WorkspaceContext
  selectionSource?: "thread" | "project" | "explicit" | null
}

export interface RepositoryFolderListing {
  path: string
  parent: string | null
  folders: { name: string; path: string }[]
}

export interface WorkspaceRepositoryDraft {
  path: string
  name: string
  shortKey: string
}

export interface WorkspaceSetupGateway {
  linkWorkspaceContext: (workspaceId: string, context: WorkspaceContext, scope: "thread" | "project", signal?: AbortSignal, confirmed?: boolean) => Promise<WorkspaceContextSelection>
  unlinkWorkspaceContext: (context: WorkspaceContext, scope: "thread" | "project", signal?: AbortSignal) => Promise<WorkspaceContextSelection>
  resolveWorkspaceContext: (context: WorkspaceContext, signal?: AbortSignal) => Promise<WorkspaceContextSelection>
  browseFolders: (path?: string, signal?: AbortSignal) => Promise<RepositoryFolderListing>
  launchWorkspace: (draftId: string, name: string, repositories: WorkspaceRepositoryDraft[]) => Promise<WorkspaceIdentity>
}

export function createMcpWorkspaceGateway(app: Pick<App, "callServerTool" | "openLink">, workspaceId?: string, reviewsAvailable = false): WorkspaceGateway & WorkspaceSetupGateway {
  async function call<T>(operation: string, args: Record<string, unknown>, signal?: AbortSignal,
    failure: (message: string, details?: unknown) => Error = message => new Error(message)): Promise<T> {
    const result = await app.callServerTool({ name: operation, arguments: args }, { signal })
    if (result.isError) {
      const message = result.content.find((block) => block.type === "text")
      throw failure(message?.text || "Unable to complete the Workspace operation.", result.structuredContent)
    }
    if (!result.structuredContent) throw new Error("The Epic server returned no Workspace data.")
    return result.structuredContent as T
  }

  function scoped<T>(operation: string, args: Record<string, unknown>, signal?: AbortSignal, failure?: (message: string, details?: unknown) => Error) {
    if (!workspaceId) return Promise.reject(new Error("Select a workspace first."))
    return call<T>(operation, { workspaceId, ...args }, signal, failure)
  }

  return {
    openExternalLink: url => openProviderLink(app, url),
    linkWorkspaceContext: (workspaceId, context, scope, signal, confirmed) => call("workspace_context_link", { workspaceId, context, scope, ...(confirmed ? { confirmed: true } : {}) }, signal),
    unlinkWorkspaceContext: (context, scope, signal) => call("workspace_context_unlink", { context, scope }, signal),
    resolveWorkspaceContext: (context, signal) => call("workspace_context_resolve", { context }, signal),
    browseFolders: (path, signal) => call("workspace_browse_folders", path === undefined ? {} : { path }, signal),
    launchWorkspace: (draftId, name, repositories) => call("workspace_launch", { draftId, name, repositories }),
    decideFlag: (flagId, verdict, expectedRevisionId, signal) => scoped("workspace_flag_decide", { flagId, verdict, expectedRevisionId }, signal,
      (message, details) => details && typeof details === "object" && "writeOutcome" in details && details.writeOutcome === "Rejected"
        ? new ReviewDecisionRejected(message) : new Error(message)),
    postFindingComment: (command, signal) => scoped("reviews_finding_comment_post", { ...command }, signal),
    readFindingIssueTarget: (findingId, signal) => scoped("reviews_finding_issue_target", { findingId }, signal),
    openFindingIssue: (command, signal) => scoped("reviews_finding_issue_open", { ...command }, signal,
      (message, details) => details && typeof details === "object" && "writeOutcome" in details && details.writeOutcome === "Rejected"
        ? new ReviewWriteRejected(message) : new Error(message)),
    readReviewOverview: (continuation = {}, signal) => scoped("workspace_findings_list", { ...continuation }, signal),
    readFindingDetail: (findingId, signal) => scoped("reviews_finding_detail", { findingId }, signal),
    readFlagDetail: (flagId, signal) => scoped("reviews_flag_detail", { flagId }, signal),
    readReviewCatalog: async (signal) => {
      if (!reviewsAvailable) throw new Error("Enable the Reviews module to browse pull requests.")
      const [catalog, membership] = await Promise.all([
        scoped<{ repositories: RepositoryReviewCatalog[] }>("reviews_catalog", {}, signal),
        scoped<{ reviews: PullRequestReviewReference[] }>("reviews_list", {}, signal).then(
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
    listRepositoryChanges: (repositoryId, comparison, signal, commit) => scoped("repository_changes_list", { repositoryId, comparison, ...(commit ? { commit } : {}) }, signal),
    listRepositoryCommits: (repositoryId, query, signal) => scoped("repository_commits_list", { repositoryId, ...(query ? { query } : {}) }, signal),
    readRepositoryPatch: (repositoryId, { layer, path }, { headCommit, baseCommit, comparison, commit }, signal) =>
      scoped("repository_changes_patch", { repositoryId, layer, path, headCommit, baseCommit, comparison, commit }, signal),
    reviewPullRequest: (repositoryId, identity, signal) => scoped("reviews_pull_request_review", { repositoryId, identity }, signal),
    readPullRequestDetail: (repositoryId, identity, signal) => scoped("reviews_pull_request_detail", { repositoryId, identity }, signal),
    listSettingsPages: async (signal) => (await call<{ pages: SettingsPageDefinition[] }>("settings_pages_list", {}, signal)).pages,
    getSettingsPage: (pageId, signal) => call("settings_page_get", { pageId }, signal),
    saveSettingsPage: (pageId, values, signal) => call("settings_page_save", { pageId, values }, signal),
  }
}
