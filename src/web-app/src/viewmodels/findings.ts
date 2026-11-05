// Presentation contracts describe evidence without establishing domain policy.
export type ReviewCollection = "flags" | "findings" | "archive"
export type SeverityTone = "critical" | "high" | "medium" | "low" | "neutral"
export type PublicationStatus = "Not posted" | "Posted" | "Needs linking"

export interface ReviewOwnerViewModel {
  repositoryKey: string
  repositoryName: string
  branch: string | null
  commit: string | null
  pullRequestNumber: number | null
  pullRequestUrl: string | null
}

export interface CodeExcerptViewModel {
  id: string | null
  path: string
  language: string
  firstLine: number
  sourceLines?: string | null
  highlightedLineLabel?: string
  lines: readonly string[]
  highlightedLines: readonly number[]
}

export interface ConcernContentRevisionViewModel {
  id: string
  repositoryKey: string
  title: string
  shortDescription: string
  severity: { label: string; tone: SeverityTone }
  reporter: { name: string; role: string } | null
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
  reproductionPlan?: string | null
  reproductionRunCount?: number | null
  reproductionReport: {
    preconditions: string
    instructions: readonly string[]
    expectedResult: string
    actualResult: string | null
    runs:
      | readonly {
          outcome:
            | "reproduced"
            | "not_reproduced"
            | "inconclusive"
            | "blocked"
            | "not_run"
          suppliedBy: string
          output: string
        }[]
      | null
  } | null
  citations:
    | readonly {
        title: string
        description: string
        reference: string
        url: string | null
      }[]
    | null
}

export interface FlagAttribution {
  name: string
  raisedAt: string
  flagDisplayId: string
}

export interface FindingViewModel {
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

export interface FlagViewModel {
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
  query: string
  pullRequestNumber: string
  severity: string
  repositoryKey: string
  publication: string
}

export type ReviewGrouping = "severity" | "repository" | "none"
