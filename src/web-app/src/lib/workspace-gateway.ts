import type { FlagVerdict, FlagDecisionReceipt, ReviewSnapshot, ReviewContinuation, FindingDetail, FlagDetail } from "./review-contracts.ts"
import type { DomainDrivenDesignGateway } from "../modules/domain-driven-design/gateway.ts"

export interface WorkspaceIdentity {
  id: string
  code: string
  name: string
  repositories?: WorkspaceRepositoryIdentity[]
}

export interface WorkspaceRepositoryIdentity {
  id: string
  name: string
}

export type RepositoryComparison = "workingTree" | "againstMain" | "previousCommit" | "againstCommit"
export type ChangeLayer = "staged" | "unstaged" | "conflict" | "committed"

export interface ChangedFile {
  path: string
  oldPath?: string | null
  layer: ChangeLayer
  status: string
}

export interface RepositoryChangeList {
  branch: string | null
  headCommit: string | null
  baseRef: string | null
  baseCommit: string | null
  files: ChangedFile[]
  comparison: RepositoryComparison
  commit: string | null
}

export interface RepositoryCommit {
  sha: string
  shortSha: string
  subject: string
  author: string
  committedAt: string
}

export type RepositoryPatch = { state: "text"; text: string }
  | { state: "binary" | "conflict" | "tooLarge" | "empty" | "directory" }

export interface PullRequestIdentity {
  repository: { provider: string; organization: string; nativeRepositoryId: string }
  reference: string
}

export interface RepositoryReviewCatalog {
  reviewError?: string
  workspaceName: string
  repositoryName: string
  shortName: string | null
  checkoutPath: string | null
  repositoryId: string
  loadError: string | null
  pullRequests: {
    identity: PullRequestIdentity
    number: number | null
    externalReference: string | null
    title: string | null
    createdBy: string | null
    description: string | null
    status: string | null
    isDraft: boolean | null
    webUrl: string | null
    observedAtUtc: string
    isLocal: boolean
  }[]
}

export interface RepositoryPullRequestDetail {
  repositoryId: string
  repositoryName: string
  details: PullRequestReviewDetails
}

export interface PullRequestReviewDetails {
  summary: RepositoryReviewCatalog["pullRequests"][number]
  createdBy: string
  sourceBranch: string
  targetBranch: string
  description: string | null
  mergeStatus: string
  requiredApprovals: number | null
  activeThreads: number
  resolvedThreads: number
  commentCount: number
  commits: { id: string; author: string; comment: string }[]
  changes: { path: string; changeType: string; addedLines: number | null; modifiedLines: number | null; removedLines: number | null; webUrl?: string | null; originalPath?: string | null }[]
  reviewers: { displayName: string; isRequired: boolean | null; vote: number }[]
  policies: { name: string; status: string; isBlocking: boolean }[]
}


export type SettingsValues = Record<string, string | boolean | null>
export interface SettingsFieldDefinition {
  id: string
  label: string
  editor: "url" | "multiline" | "status"
  readOnly: boolean
  maximumLength?: number | null
}
export interface SettingsPageDefinition {
  id: string
  title: string
  fields: SettingsFieldDefinition[]
}

export interface WorkspaceGateway extends DomainDrivenDesignGateway {
  openExternalLink(url: string): Promise<void>
  listSettingsPages(signal?: AbortSignal): Promise<SettingsPageDefinition[]>
  getSettingsPage(pageId: string, signal?: AbortSignal): Promise<SettingsValues>
  saveSettingsPage(pageId: string, values: SettingsValues, signal?: AbortSignal): Promise<SettingsValues>
  decideFlag(flagId: string, verdict: FlagVerdict, signal?: AbortSignal): Promise<FlagDecisionReceipt>
  readReviewOverview(continuation?: ReviewContinuation, signal?: AbortSignal): Promise<ReviewSnapshot>
  readFindingDetail(findingId: string, signal?: AbortSignal): Promise<FindingDetail>
  readFlagDetail(flagId: string, signal?: AbortSignal): Promise<FlagDetail>
  listRepositoryChanges(repositoryId: string, comparison: RepositoryComparison, signal?: AbortSignal, commit?: string): Promise<RepositoryChangeList>
  listRepositoryCommits(repositoryId: string, query?: string, signal?: AbortSignal): Promise<RepositoryCommit[]>
  readRepositoryPatch(repositoryId: string, file: ChangedFile, changes: RepositoryChangeList, signal?: AbortSignal): Promise<RepositoryPatch>
  readReviewCatalog(signal?: AbortSignal): Promise<RepositoryReviewCatalog[]>
  readPullRequestDetail(repositoryId: string, identity: PullRequestIdentity, signal?: AbortSignal): Promise<RepositoryPullRequestDetail>
  reviewPullRequest(repositoryId: string, identity: PullRequestIdentity, signal?: AbortSignal): Promise<RepositoryReviewCatalog["pullRequests"][number]>
}
