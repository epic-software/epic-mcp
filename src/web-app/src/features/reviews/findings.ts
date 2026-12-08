import type { Immutable } from "./review-state.ts"
import type { FindingCommentReceipt, FindingIssueReceipt, ReproductionEvidence, FlagDecisionReceipt, FlagSummary, PublicationHistoryUnavailable, RevisionLocation } from "./review-contracts.ts"
// Presentation contracts describe evidence without establishing domain policy.
export type ReviewCollection = "flags" | "findings" | "archive"
export type SeverityTone = "critical" | "high" | "medium" | "low" | "neutral"
export type PublicationStatus = "Not posted" | "Posted" | "Needs linking" | "History unavailable"

export interface ReviewOwnerViewModel {
  repositoryId: string
  repositoryName: string
  branch: string | null
  commit: string | null
  hasPullRequest: boolean
  pullRequestObservedAt?: string | null
  pullRequestNumber: number | null
  pullRequestUrl: string | null
}

export interface CodeExcerptViewModel {
  id: string | null
  path: string
  language: string
  firstLine: number | null
  repositoryKey?: string
  commit?: string
  sourceLines?: string | null
  highlightedLineLabel?: string
  lines: readonly string[]
  highlightedLines: readonly number[]
}

export interface ConcernContentRevisionViewModel {
  id: string
  repositoryId: string
  title: string
  shortDescription: string
  severity: { label: string; tone: SeverityTone }
  reporter: { name: string; role: string } | null
  evidenceLoaded?: boolean
  location?: RevisionLocation
  claimAssessment?: string | null
  claimRationale: string | null
  likelihood: string | null
  codeExcerpts: readonly CodeExcerptViewModel[] | null
  primaryCodeExcerptId?: string | null
  chainOfEvents:
    | readonly {
        description: string
        codeExcerptId: string | null
      }[]
    | null
  reproductionReport: Immutable<ReproductionEvidence> | null
  citations:
    | readonly {
        title: string
        description: string
        reference: string
        url: string | null
        captures?: readonly { passage: string; suppliedBy: string | null }[] | null
      }[]
    | null
}

interface FlagAttribution {
  name: string
  raisedAt: string
  flagDisplayId: string
}

interface FindingViewModel {
  detailLoaded?: boolean
  hasLinkedGitHubRepository?: boolean
  hasPostedComment?: boolean
  publicationHistoryUnavailable?: PublicationHistoryUnavailable
  id: string
  displayId?: string
  owner: ReviewOwnerViewModel
  raisedBy?: FlagAttribution | null
  origin: { kind: "Direct" } | { kind: "AcceptedFlag"; flagId: string }
  initialContentRevisionId: string
  currentContentRevisionId: string
  createdAt: string
  updatedAt: string
}

interface FlagViewModel {
  source: FlagSummary["source"]
  raisedBy?: FlagAttribution
  decision?: FlagDecisionReceipt | null
  id: string
  displayId?: string
  owner: ReviewOwnerViewModel
  state: "Raised" | "Accepted" | "Dismissed"
  contentRevisionId: string
  raisedAt: string
  findingId: string | null
}

// Publication and draft placement stay outside immutable authored content.
export interface ReviewRemarkViewModel {
  findingId: string
  body: string
  path: string | null
  lineLabel: string
  publicationStatus: PublicationStatus
  categoryDraft: string
}

export interface ReviewWorkspaceViewModel {
  commentPublications?: readonly Immutable<FindingCommentReceipt>[]
  issuePublications?: readonly Immutable<FindingIssueReceipt>[]
  findings: readonly FindingViewModel[]
  flags: readonly FlagViewModel[]
  contentRevisions: readonly ConcernContentRevisionViewModel[]
  remarks: readonly ReviewRemarkViewModel[]
  archivedFindingIds: readonly string[]
}

export interface FindingDetailViewModel {
  finding: FindingViewModel
  content: ConcernContentRevisionViewModel
  initialContent: ConcernContentRevisionViewModel
  remark: ReviewRemarkViewModel | null
}

export interface ReviewRowViewModel {
  hasPostedComment?: boolean
  publicationHistoryUnavailable?: PublicationHistoryUnavailable
  commentPublications?: readonly Immutable<FindingCommentReceipt>[]
  issuePublications?: readonly Immutable<FindingIssueReceipt>[]
  flagState?: "Raised" | "Accepted" | "Dismissed"
  source?: FlagSummary["source"]
  decision?: FlagDecisionReceipt | null
  id: string
  displayId?: string
  kind: "Finding" | "Flag"
  owner: ReviewOwnerViewModel
  content: ConcernContentRevisionViewModel
  date: string
  originLabel: string
  raisedBy?: FlagAttribution | null
  remark: ReviewRemarkViewModel | null
}

export interface ReviewFilters {
  branch?: string
  query: string
  pullRequestNumber: string
  severity: string
  repositoryId: string
  publication: string
}

export type ReviewGrouping = "severity" | "repository" | "none"
