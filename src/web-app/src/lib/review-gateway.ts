import type { FindingCommentReceipt, FindingIssueReceipt, FindingIssueTarget, OpenFindingIssue, PostFindingComment, FindingDetail, FlagDecisionReceipt, FlagDetail, FlagVerdict, ReviewContinuation, ReviewSnapshot } from "./review-contracts.ts"

export interface ReviewReader {
  readReviewOverview(continuation?: ReviewContinuation, signal?: AbortSignal): Promise<ReviewSnapshot>
  readFindingDetail(findingId: string, signal?: AbortSignal): Promise<FindingDetail>
  readFlagDetail(flagId: string, signal?: AbortSignal): Promise<FlagDetail>
}

export class ReviewWriteRejected extends Error {}
export class ReviewDecisionRejected extends ReviewWriteRejected {}

export interface FlagDecisionWriter {
  decideFlag(flagId: string, verdict: FlagVerdict, expectedRevisionId: string, signal?: AbortSignal): Promise<FlagDecisionReceipt>
}

export interface FindingCommentWriter {
  postFindingComment(command: PostFindingComment, signal?: AbortSignal): Promise<FindingCommentReceipt>
}

export interface FindingIssueWriter {
  readFindingIssueTarget(findingId: string, signal?: AbortSignal): Promise<FindingIssueTarget>
  openFindingIssue(command: OpenFindingIssue, signal?: AbortSignal): Promise<FindingIssueReceipt>
}

export type ReviewGateway = ReviewReader & FlagDecisionWriter & FindingCommentWriter & FindingIssueWriter
