export type ReviewRecord = { kind: "Finding" | "Flag"; id: string }
export type FlagVerdict = "Accepted" | "Dismissed"
export type FlagStatus = "Raised" | FlagVerdict
export interface FlagDecisionAttempt { verdict: FlagVerdict; expectedRevisionId: string }
export type FlagDecisionAttempts = Readonly<Record<string, Readonly<FlagDecisionAttempt>>>
export type ReviewSeverity = "Critical" | "High" | "Medium" | "Low"
export type ExecutionStatus = "Reproduced" | "NotReproduced" | "Inconclusive" | "Blocked" | "NotRun"

export interface FlagDecisionReceipt {
  flagId: string
  verdict: FlagVerdict
  findingId: string | null
  decidedBy: string
  decidedAt: string
}
export interface ReviewScope {
  repositoryId: string
  repositoryName: string | null
  pullRequest: { number: number | null; url: string | null; branch: string | null; observedAtUtc?: string | null } | null
}
export interface Reporter { displayName: string; initials: string | null; externalSubject: string | null }
export interface RevisionLocation { path: string; sourceLines: string | null }
export interface RevisionSummary {
  id: string
  repositoryKey: string
  title: string
  description: string
  severity: ReviewSeverity
  reporter: Reporter | null
  location?: RevisionLocation
}
export interface FlagAttribution { name: string; raisedAt: string; flagDisplayId: string }
export interface FindingSummary {
  hasPostedComment?: boolean
  id: string
  displayId: string
  scope: ReviewScope
  revision: RevisionSummary
  initialRevisionId: string
  sourceFlagId: string | null
  raisedBy: FlagAttribution | null
  createdAt: string
  updatedAt: string
}

/** Pins the reviewed commit independently of the pull request and later revisions. */
export interface FlagReviewSource {
  /** The reviewed branch, or null when the checkout had no known branch. */
  branch: string | null
  /** The full lowercase SHA as 40 or 64 hexadecimal characters. */
  commit: string
  /** The retained browser link, or null when no usable link is available. */
  commitUrl: string | null
}

export interface FlagSummary {
  id: string
  displayId: string
  scope: ReviewScope
  revision: RevisionSummary
  status: FlagStatus
  raisedBy: FlagAttribution
  /** The retained {@link FlagReviewSource}, or null for a Flag created before source capture. */
  source: FlagReviewSource | null
  decision: FlagDecisionReceipt | null
}
export interface ReviewPage<T> { items: T[]; nextCursor: number | null }
export interface ReviewSnapshot { findings: ReviewPage<FindingSummary>; flags: ReviewPage<FlagSummary> }
export interface ReviewContinuation { findingCursor?: number | null; flagCursor?: number | null; pageSize?: number }
export interface CodeExcerpt {
  id: string | null
  repositoryKey: string
  path: string
  sourceLines: string | null
  startLine: number | null
  text: string
  commit: string
  highlightedRanges: { startLine: number; endLine: number }[]
}
export interface VerificationEvidence {
  id: string
  revisionRepositoryKey: string
  revisionId: string
  sourceRepositoryKey: string
  sourceCommit: string
  outcome: string
  location: { repositoryKey: string; commit: string; path: string; sourceLines: string | null } | null
  recordedAt: string | null
  reproductionDate: string | null
  suppliedAuthority: string | null
  preconditions: string | null
  scope: string | null
}
export interface ReproductionEvidence {
  plan: string
  runs: { outcome: ExecutionStatus; suppliedBy: string | null; output: string | null }[] | null
  verification: VerificationEvidence[] | null
}
export interface Citation { reference: string; description: string | null; captures: { passage: string; suppliedBy: string | null }[] | null }
export interface ReviewEvidence {
  reporter: Reporter | null
  claimAssessment: string | null
  codeExcerpts: CodeExcerpt[] | null
  chainOfEvents: { description: string; codeExcerptId: string | null }[] | null
  reproduction: ReproductionEvidence | null
  citations: Citation[] | null
}
export interface ReviewPresentation { primaryCodeExcerptId: string | null; claimRationale: string | null; likelihood: string | null }
export interface EvidenceRevision extends Omit<RevisionSummary, "reporter" | "location"> { evidence: ReviewEvidence; presentation: ReviewPresentation }
export interface PublicationHistoryUnavailable { comments: boolean; issues: boolean }
export interface FindingDetail {
  summary: FindingSummary
  hasLinkedGitHubRepository?: boolean
  initialRevision: EvidenceRevision
  currentRevision: EvidenceRevision
  comments: FindingCommentReceipt[]
  issues: FindingIssueReceipt[]
  publicationHistoryUnavailable?: PublicationHistoryUnavailable
}
export interface FlagDetail { summary: FlagSummary; revision: EvidenceRevision }

export interface CommentPlacement { path: string; startLine: number; endLine: number; sourceRevision: string }
export interface PostFindingComment {
  findingId: string
  revisionId: string
  operationKey: string
  body: string
  placement: CommentPlacement | null
}
export interface FindingCommentReceipt extends PostFindingComment {
  status: "Uncertain" | "Rejected" | "Posted"
  comment: { pullRequest: { repository: { provider: string; organization: string; nativeRepositoryId: string }; reference: string }; kind: "General" | "File"; commentId: string; threadId: string | null } | null
  message: string | null
  postedAt: string | null
}

export type RepositoryVisibility = "Private" | "Internal" | "Public"
export interface FindingIssueConfirmation {
  confirmedVisibility: RepositoryVisibility
  confirmedRepositoryId: string
}

export interface OpenFindingIssue extends FindingIssueConfirmation {
  findingId: string
  revisionId: string
  operationKey: string
  title: string
  body: string
}
export interface FindingIssueReference {
  repository: { provider: string; organization: string; nativeRepositoryId: string }
  number: number
  issueId: string
  webUrl: string
}
export interface FindingIssueReceipt extends Omit<OpenFindingIssue, "confirmedRepositoryId"> {
  status: "Uncertain" | "Rejected" | "Opened"
  issue: FindingIssueReference | null
  message: string | null
  openedAt: string | null
  repositoryUrl?: string | null
}
export interface FindingIssueTarget {
  repositoryName: string
  webUrl: string
  visibility: RepositoryVisibility
  acceptsIssues: boolean
  nativeRepositoryId: string
}

// Pull request reviews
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
  canOpenWorktree?: boolean
  worktreeUnavailableReason?: string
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
  policies: { name: string; status: string; isBlocking: boolean; note?: string | null }[]
}
