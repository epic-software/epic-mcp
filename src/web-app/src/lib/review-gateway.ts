import type { FindingCommentReceipt, PostFindingComment, FindingDetail, FlagDecisionReceipt, FlagDetail, FlagVerdict, ReviewContinuation, ReviewSnapshot } from "./review-contracts.ts"

export interface ReviewReader {
  readReviewOverview(continuation?: ReviewContinuation, signal?: AbortSignal): Promise<ReviewSnapshot>
  readFindingDetail(findingId: string, signal?: AbortSignal): Promise<FindingDetail>
  readFlagDetail(flagId: string, signal?: AbortSignal): Promise<FlagDetail>
}

export class ReviewDecisionRejected extends Error {}

export interface FlagDecisionWriter {
  decideFlag(flagId: string, verdict: FlagVerdict, expectedRevisionId: string, signal?: AbortSignal): Promise<FlagDecisionReceipt>
}

export interface FindingCommentWriter {
  postFindingComment(command: PostFindingComment, signal?: AbortSignal): Promise<FindingCommentReceipt>
}

export type ReviewGateway = ReviewReader & FlagDecisionWriter & FindingCommentWriter
