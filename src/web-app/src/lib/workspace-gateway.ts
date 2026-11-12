import type { BoundedContext, BoundedContextInput, Concept, ConceptInput, ConceptRelationship, ConceptRelationshipInput, ConceptField, ConceptFieldInput, DomainModel } from "@/domain/model"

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

export interface WorkspaceReviewRepository {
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
  summary: WorkspaceReviewRepository["pullRequests"][number]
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
  changes: { path: string; changeType: string; addedLines: number | null; modifiedLines: number | null; removedLines: number | null; webUrl?: string | null }[]
  reviewers: { displayName: string; isRequired: boolean; vote: number }[]
  policies: { name: string; status: string; isBlocking: boolean }[]
}

export interface PersistedFinding {
  id: string
  displayId: string
  repositoryKey: string
  repositoryName: string | null
  pullRequestNumber: number | null
  pullRequestUrl: string | null
  branch: string | null
  sourceFlagId: string | null
  raisedBy?: { name: string; raisedAt: string; flagDisplayId: string } | null
  createdAt: string
  updatedAt: string
  initialRevision: PersistedFindingRevision
  currentRevision: PersistedFindingRevision
}

export interface PersistedFlag {
  repositoryName?: string | null
  id: string
  displayId: string
  repositoryKey: string
  pullRequestNumber: number | null
  pullRequestUrl: string | null
  branch: string | null
  status: "Raised" | "Accepted" | "Dismissed"
  raisedAt: string
  findingId: string | null
  revision: PersistedFindingRevision
}

export interface PersistedFindingRevision {
  id: string
  title: string
  description: string
  severity: string
  chainOfEvents: { description: string; codeExcerptId: string | null }[] | null
  codeExcerpts: { id: string | null; path: string; lines: string | null; text: string; commit: string; highlightedRanges: { startLine: number; endLine: number }[] }[] | null
  reporterName: string | null
  primaryCodeExcerptId?: string | null
  claimAssessment: string | null
  claimRationale?: string | null
  likelihood?: string | null
  reproductionPlan: string | null
  reproductionRunCount?: number | null
}

export const COMMENT_WRITING_STYLE_MAX_LENGTH = 1000

export interface WorkspaceSettings {
  azureDevOpsOrganizationUrl: string | null
  azureDevOpsCommentWritingStyle: string
  azureDevOpsPatConfigured: boolean
}

export type WorkspaceSettingsInput = Pick<WorkspaceSettings, "azureDevOpsOrganizationUrl" | "azureDevOpsCommentWritingStyle">

export interface WorkspaceGateway {
  openExternalLink(url: string): Promise<void>
  readSettings(signal?: AbortSignal): Promise<WorkspaceSettings>
  saveSettings(input: WorkspaceSettingsInput): Promise<WorkspaceSettings>
  decideFlag(id: string, accept: boolean): Promise<void>
  readFindings(signal?: AbortSignal): Promise<{ findings: PersistedFinding[]; flags: PersistedFlag[] }>
  listRepositoryChanges(repositoryId: string, comparison: RepositoryComparison, signal?: AbortSignal, commit?: string): Promise<RepositoryChangeList>
  listRepositoryCommits(repositoryId: string, query?: string, signal?: AbortSignal): Promise<RepositoryCommit[]>
  readRepositoryPatch(repositoryId: string, file: ChangedFile, changes: RepositoryChangeList, signal?: AbortSignal): Promise<RepositoryPatch>
  readReviewCatalog(signal?: AbortSignal): Promise<WorkspaceReviewRepository[]>
  readPullRequestDetail(repositoryId: string, identity: PullRequestIdentity, signal?: AbortSignal): Promise<RepositoryPullRequestDetail>
  reviewPullRequest(repositoryId: string, identity: PullRequestIdentity, signal?: AbortSignal): Promise<WorkspaceReviewRepository["pullRequests"][number]>
  readModel(signal?: AbortSignal): Promise<DomainModel>
  saveBoundedContext(input: BoundedContextInput, id?: string): Promise<BoundedContext>
  saveConcept(contextId: string, input: ConceptInput, id?: string): Promise<Concept>
  createMember(contextId: string, sourceId: string, input: ConceptInput, role: string): Promise<{ concept: Concept; relationships: ConceptRelationship[] }>
  saveRelationship(contextId: string, sourceId: string, input: ConceptRelationshipInput): Promise<ConceptRelationship>
  removeRelationship(contextId: string, sourceId: string, role: string): Promise<void>
  saveField(contextId: string, conceptId: string, input: ConceptFieldInput, id?: string): Promise<ConceptField>
  removeField(contextId: string, conceptId: string, id: string): Promise<void>
}
