import { PayloadMismatch, flag, list, nullable, number, oneOf, optional, shape, text, type Parser } from "@epic/web-ui/payload"
import type {
  Citation, CodeExcerpt, CommentPlacement, EvidenceRevision, ExecutionStatus, FindingCommentReceipt, FindingDetail,
  FindingIssueReceipt, FindingIssueReference, FindingIssueTarget, FindingSummary, FlagAttribution, FlagDecisionReceipt,
  FlagDetail, FlagStatus, FlagSummary, FlagVerdict, Reporter, ReproductionEvidence, RepositoryVisibility, ReviewEvidence,
  ReviewPage, ReviewPresentation, ReviewScope, ReviewSeverity, ReviewSnapshot, RevisionSummary, VerificationEvidence,
} from "./review-contracts.ts"

// Parsers for the Reviews tool results. Each one mirrors a type in review-contracts.ts, which mirrors the C# DTOs.

const flagVerdict: Parser<FlagVerdict> = oneOf("Accepted", "Dismissed")
const flagStatus: Parser<FlagStatus> = oneOf("Raised", "Accepted", "Dismissed")
const severity: Parser<ReviewSeverity> = oneOf("Critical", "High", "Medium", "Low")
const executionStatus: Parser<ExecutionStatus> = oneOf("Reproduced", "NotReproduced", "Inconclusive", "Blocked", "NotRun")
const visibility: Parser<RepositoryVisibility> = oneOf("Private", "Internal", "Public")
const hostedRepository = shape<FindingIssueReference["repository"]>({ provider: text, organization: text, nativeRepositoryId: text })

const reporter = shape<Reporter>({ displayName: text, initials: nullable(text), externalSubject: nullable(text) })
const scope = shape<ReviewScope>({
  repositoryId: text,
  repositoryName: nullable(text),
  pullRequest: nullable(shape<NonNullable<ReviewScope["pullRequest"]>>({
    number: nullable(number), url: nullable(text), branch: nullable(text), observedAtUtc: optional(nullable(text)),
  })),
})
const revisionMembers = { id: text, repositoryKey: text, title: text, description: text, severity }
const revisionSummary = shape<RevisionSummary>({
  ...revisionMembers, reporter: nullable(reporter),
  location: optional(shape<NonNullable<RevisionSummary["location"]>>({ path: text, sourceLines: nullable(text) })),
})
const attribution = shape<FlagAttribution>({ name: text, raisedAt: text, flagDisplayId: text })

const findingSummary = shape<FindingSummary>({
  hasPostedComment: optional(flag),
  id: text,
  displayId: text,
  scope,
  revision: revisionSummary,
  initialRevisionId: text,
  sourceFlagId: nullable(text),
  raisedBy: nullable(attribution),
  createdAt: text,
  updatedAt: text,
})

const decisionReceipt = shape<FlagDecisionReceipt>({
  flagId: text, verdict: flagVerdict, findingId: nullable(text), decidedBy: text, decidedAt: text,
})

export const flagDecisionReceipt: Parser<FlagDecisionReceipt> = (value, path) => {
  const receipt = decisionReceipt(value, path)
  if (receipt.verdict === "Accepted") {
    const findingPath = path ? path + ".findingId" : "findingId"
    if (!text(receipt.findingId, findingPath).trim()) throw new PayloadMismatch(`${findingPath} must be a nonblank Finding ID`)
  }
  return receipt
}

const flagSummary = shape<FlagSummary>({
  id: text,
  displayId: text,
  scope,
  revision: revisionSummary,
  status: flagStatus,
  raisedBy: attribution,
  source: nullable(shape<NonNullable<FlagSummary["source"]>>({ branch: nullable(text), commit: text, commitUrl: nullable(text) })),
  decision: nullable(flagDecisionReceipt),
})

function page<T>(item: Parser<T>) {
  return shape<ReviewPage<T>>({ items: list(item), nextCursor: nullable(number) })
}

export const reviewSnapshot = shape<ReviewSnapshot>({ findings: page(findingSummary), flags: page(flagSummary) })

const codeExcerpt = shape<CodeExcerpt>({
  id: nullable(text),
  repositoryKey: text,
  path: text,
  sourceLines: nullable(text),
  startLine: nullable(number),
  text,
  commit: text,
  highlightedRanges: list(shape<CodeExcerpt["highlightedRanges"][number]>({ startLine: number, endLine: number })),
})
const verification = shape<VerificationEvidence>({
  id: text,
  revisionRepositoryKey: text,
  revisionId: text,
  sourceRepositoryKey: text,
  sourceCommit: text,
  outcome: text,
  location: nullable(shape<NonNullable<VerificationEvidence["location"]>>({
    repositoryKey: text, commit: text, path: text, sourceLines: nullable(text),
  })),
  recordedAt: nullable(text),
  reproductionDate: nullable(text),
  suppliedAuthority: nullable(text),
  preconditions: nullable(text),
  scope: nullable(text),
})
const reproduction = shape<ReproductionEvidence>({
  plan: text,
  runs: nullable(list(shape<NonNullable<ReproductionEvidence["runs"]>[number]>({
    outcome: executionStatus, suppliedBy: nullable(text), output: nullable(text),
  }))),
  verification: nullable(list(verification)),
})
const citation = shape<Citation>({
  reference: text,
  description: nullable(text),
  captures: nullable(list(shape<NonNullable<Citation["captures"]>[number]>({ passage: text, suppliedBy: nullable(text) }))),
})
const evidence = shape<ReviewEvidence>({
  reporter: nullable(reporter),
  claimAssessment: nullable(text),
  codeExcerpts: nullable(list(codeExcerpt)),
  chainOfEvents: nullable(list(shape<NonNullable<ReviewEvidence["chainOfEvents"]>[number]>({
    description: text, codeExcerptId: nullable(text),
  }))),
  reproduction: nullable(reproduction),
  citations: nullable(list(citation)),
})
const presentation = shape<ReviewPresentation>({
  primaryCodeExcerptId: nullable(text), claimRationale: nullable(text), likelihood: nullable(text),
})
const evidenceRevision = shape<EvidenceRevision>({ ...revisionMembers, evidence, presentation })

const placement = shape<CommentPlacement>({ path: text, startLine: number, endLine: number, sourceRevision: text })
type PostedComment = NonNullable<FindingCommentReceipt["comment"]>
const commentReference = shape<PostedComment>({
  pullRequest: shape<PostedComment["pullRequest"]>({ repository: hostedRepository, reference: text }),
  kind: oneOf("General", "File"),
  commentId: text,
  threadId: nullable(text),
})
const commentReceipt = shape<FindingCommentReceipt>({
  findingId: text,
  revisionId: text,
  operationKey: text,
  body: text,
  placement: nullable(placement),
  status: oneOf("Uncertain", "Rejected", "Posted"),
  comment: nullable(commentReference),
  message: nullable(text),
  postedAt: nullable(text),
})

export const findingCommentReceipt: Parser<FindingCommentReceipt> = (value, path) => {
  const receipt = commentReceipt(value, path)
  if (receipt.status === "Posted" && receipt.comment === null) {
    commentReference(receipt.comment, path ? path + ".comment" : "comment")
  }
  return receipt
}

const issueReference = shape<FindingIssueReference>({ repository: hostedRepository, number, issueId: text, webUrl: text })
const issueReceipt = shape<FindingIssueReceipt>({
  findingId: text,
  revisionId: text,
  operationKey: text,
  title: text,
  body: text,
  confirmedVisibility: visibility,
  status: oneOf("Uncertain", "Rejected", "Opened"),
  issue: nullable(issueReference),
  message: nullable(text),
  openedAt: nullable(text),
  repositoryUrl: optional(nullable(text)),
})
export const findingIssueReceipt: Parser<FindingIssueReceipt> = (value, path) => {
  const receipt = issueReceipt(value, path)
  // The dialog can only clear its saved attempt once there is a receipt it can show.
  if (receipt.status === "Opened" && receipt.issue === null) {
    issueReference(receipt.issue, path ? path + ".issue" : "issue")
  }
  return receipt
}
export const findingIssueTarget = shape<FindingIssueTarget>({
  repositoryName: text, webUrl: text, visibility, acceptsIssues: flag, nativeRepositoryId: text,
})

type FindingDetailPayload = Omit<FindingDetail, "comments" | "issues" | "publicationHistoryUnavailable"> & {
  comments?: unknown
  issues?: unknown
  publicationHistoryUnavailable?: unknown
}
const unvalidated: Parser<unknown> = value => value
const findingDetailPayload = shape<FindingDetailPayload>({
  summary: findingSummary,
  hasLinkedGitHubRepository: optional(flag),
  initialRevision: evidenceRevision,
  currentRevision: evidenceRevision,
  comments: unvalidated,
  issues: unvalidated,
  publicationHistoryUnavailable: unvalidated,
})
const commentHistory = list(findingCommentReceipt)
const issueHistory = list(findingIssueReceipt)

function readPublicationHistory<T>(parse: Parser<T[]>, value: unknown, path: string): T[] | undefined {
  if (value === undefined) return undefined
  try {
    return parse(value, path)
  } catch (error) {
    // A receipt mismatch prevents confirmation of the history, while its evidence is still usable.
    if (!(error instanceof PayloadMismatch)) throw error
    return undefined
  }
}

export const findingDetail: Parser<FindingDetail> = (value, path) => {
  const { comments: rawComments, issues: rawIssues, publicationHistoryUnavailable: _clientState, ...detail } =
    findingDetailPayload(value, path)
  const comments = readPublicationHistory(commentHistory, rawComments, path ? path + ".comments" : "comments")
  const issues = readPublicationHistory(issueHistory, rawIssues, path ? path + ".issues" : "issues")
  if (comments !== undefined && issues !== undefined) return { ...detail, comments, issues }
  return { ...detail, comments: comments ?? [], issues: issues ?? [],
    publicationHistoryUnavailable: { comments: comments === undefined, issues: issues === undefined } }
}
export const flagDetail = shape<FlagDetail>({ summary: flagSummary, revision: evidenceRevision })
