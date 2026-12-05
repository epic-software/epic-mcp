import { PayloadMismatch, dictionary, flag, list, nullable, number, oneOf, optional, shape, text, type Parser } from "@epic/web-ui/payload"
import type { RepositoryFolderListing, WorkspaceContext, WorkspaceContextSelection, WorkspaceEntry } from "./workspace-entry.ts"
import type { PullRequestReviewReference } from "./review-membership.ts"
import type {
  ChangedFile, ChangeLayer, PullRequestIdentity, PullRequestReviewDetails, RepositoryChangeList, RepositoryCommit,
  RepositoryComparison, RepositoryPatch, RepositoryPullRequestDetail, RepositoryReviewCatalog, SettingsFieldDefinition,
  SettingsPageDefinition, SettingsValues, WorkspaceIdentity, WorkspaceRepositoryIdentity,
} from "./workspace-gateway.ts"

// Parsers for the Workspace, repository, pull request and settings tool results.

const context = shape<WorkspaceContext>({
  authority: text, threadId: optional(nullable(text)), projectId: optional(nullable(text)),
})
export const workspaceContextSelection = shape<WorkspaceContextSelection>({
  workspaceId: nullable(text),
  source: nullable(oneOf("thread", "project")),
  context: nullable(context),
  requiresConfirmation: optional(flag),
  requestedWorkspaceId: optional(nullable(text)),
})

export const repositoryFolderListing = shape<RepositoryFolderListing>({
  path: text,
  parent: nullable(text),
  folders: list(shape<RepositoryFolderListing["folders"][number]>({ name: text, path: text })),
})

export const workspaceIdentity = shape<WorkspaceIdentity>({
  id: text,
  code: text,
  name: text,
  repositories: optional(list(shape<WorkspaceRepositoryIdentity>({ id: text, name: text }))),
})

type EntryFields = Omit<WorkspaceEntry, "mode" | "workspace" | "context"> & {
  workspace?: WorkspaceIdentity | null
  context?: WorkspaceContext | null
}
const workspaceEntryFields = shape<EntryFields>({
  workspaces: list(workspaceIdentity),
  reviewsAvailable: flag,
  selectionSource: optional(nullable(oneOf("thread", "project", "explicit"))),
  workspace: optional(nullable(workspaceIdentity)),
  context: optional(nullable(context)),
})
const setupEntryFields = shape<{ firstWorkspace: boolean; draftId: string }>({ firstWorkspace: flag, draftId: text })
const entryMode = shape<{ mode: "setup" | "workspace" }>({ mode: oneOf("setup", "workspace") })

export const workspaceEntry: Parser<WorkspaceEntry> = (value, path) => {
  const { mode } = entryMode(value, path)
  const { workspaces, reviewsAvailable, selectionSource, workspace: selected, context: hostContext } = workspaceEntryFields(value, path)
  const workspace = selected ? workspaces.find(item => item.id === selected.id) : undefined
  if (selected && !workspace) throw new PayloadMismatch(path + ".workspace must match an entry in workspaces")
  const fields = { workspaces, workspace, reviewsAvailable, selectionSource, context: hostContext ?? undefined }
  return mode === "setup" ? { ...fields, mode, ...setupEntryFields(value, path) } : { ...fields, mode }
}

const comparison: Parser<RepositoryComparison> = oneOf("workingTree", "againstMain", "previousCommit", "againstCommit")
const layer: Parser<ChangeLayer> = oneOf("staged", "unstaged", "conflict", "committed")
const changedFile = shape<ChangedFile>({ path: text, oldPath: optional(nullable(text)), layer, status: text })
export const repositoryChangeList = shape<RepositoryChangeList>({
  branch: nullable(text),
  headCommit: nullable(text),
  baseRef: nullable(text),
  baseCommit: nullable(text),
  files: list(changedFile),
  comparison,
  commit: nullable(text),
})

export const repositoryCommits = shape<{ commits: RepositoryCommit[] }>({
  commits: list(shape<RepositoryCommit>({ sha: text, shortSha: text, subject: text, author: text, committedAt: text })),
})

/** One part of a text patch; the server returns a long patch in parts that the reader joins by following nextOffset. */
export type RepositoryPatchPart = Extract<RepositoryPatch, { state: "text" }> & { window: { offset: number; totalLength: number; nextOffset: number | null } }

const patchWindow = shape<RepositoryPatchPart["window"]>({ offset: number, totalLength: number, nextOffset: nullable(number) })
const textPatch = shape<RepositoryPatchPart>({ state: oneOf("text"), text, window: patchWindow })
const emptyPatch = shape<Exclude<RepositoryPatch, { state: "text" }>>({
  state: oneOf("binary", "conflict", "tooLarge", "empty", "directory"),
})
export const repositoryPatch: Parser<RepositoryPatchPart | Exclude<RepositoryPatch, { state: "text" }>> = (value, path) =>
  typeof value === "object" && value !== null && "state" in value && value.state === "text"
    ? textPatch(value, path) : emptyPatch(value, path)

type PullRequestSummary = RepositoryReviewCatalog["pullRequests"][number]
const pullRequestIdentity = shape<PullRequestIdentity>({
  repository: shape<PullRequestIdentity["repository"]>({ provider: text, organization: text, nativeRepositoryId: text }),
  reference: text,
})
export const pullRequestSummary = shape<PullRequestSummary>({
  identity: pullRequestIdentity,
  number: nullable(number),
  externalReference: nullable(text),
  title: nullable(text),
  createdBy: nullable(text),
  description: nullable(text),
  status: nullable(text),
  isDraft: nullable(flag),
  webUrl: nullable(text),
  observedAtUtc: text,
  isLocal: flag,
})
type CatalogRepository = Omit<RepositoryReviewCatalog, "reviewError">
const reviewCatalogPayload = shape<{ repositories: CatalogRepository[] }>({
  repositories: list(shape<CatalogRepository>({
    workspaceName: text,
    repositoryName: text,
    shortName: nullable(text),
    checkoutPath: nullable(text),
    repositoryId: text,
    loadError: nullable(text),
    pullRequests: list(pullRequestSummary),
  })),
})
export const reviewCatalog: Parser<{ repositories: CatalogRepository[] }> = (value, path) => {
  const { repositories } = reviewCatalogPayload(value, path)
  // Review membership is the only source of the UI's review error.
  return { repositories: repositories.map(({ workspaceName, repositoryName, shortName, checkoutPath, repositoryId, loadError, pullRequests }) =>
    ({ workspaceName, repositoryName, shortName, checkoutPath, repositoryId, loadError, pullRequests })) }
}
export const reviewMembership = shape<{ reviews: PullRequestReviewReference[] }>({
  reviews: list(shape<PullRequestReviewReference>({ repositoryId: text, identity: pullRequestIdentity })),
})

type Details = PullRequestReviewDetails
const pullRequestDetails = shape<Details>({
  summary: pullRequestSummary,
  createdBy: text,
  sourceBranch: text,
  targetBranch: text,
  description: nullable(text),
  mergeStatus: text,
  requiredApprovals: nullable(number),
  activeThreads: number,
  resolvedThreads: number,
  commentCount: number,
  commits: list(shape<Details["commits"][number]>({ id: text, author: text, comment: text })),
  changes: list(shape<Details["changes"][number]>({
    path: text,
    changeType: text,
    addedLines: nullable(number),
    modifiedLines: nullable(number),
    removedLines: nullable(number),
    webUrl: optional(nullable(text)),
    originalPath: optional(nullable(text)),
  })),
  reviewers: list(shape<Details["reviewers"][number]>({ displayName: text, isRequired: nullable(flag), vote: number })),
  policies: list(shape<Details["policies"][number]>({
    name: text, status: text, isBlocking: flag, note: optional(nullable(text)),
  })),
})
export const pullRequestDetail = shape<RepositoryPullRequestDetail>({
  repositoryId: text, repositoryName: text, details: pullRequestDetails,
})

const settingsField = shape<SettingsFieldDefinition>({
  id: text,
  label: text,
  editor: oneOf("url", "multiline", "status", "toggle"),
  readOnly: flag,
  maximumLength: optional(nullable(number)),
})
export const settingsPages = shape<{ pages: SettingsPageDefinition[] }>({
  pages: list(shape<SettingsPageDefinition>({ id: text, title: text, fields: list(settingsField) })),
})
// The server passes the values of a settings page through as its owner wrote them, so only the object is checked.
export const settingsValues: Parser<SettingsValues> = dictionary(value => value)
