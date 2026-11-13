import type { FindingDetail, FlagDecisionReceipt, FlagDetail, FlagVerdict, ReviewContinuation, ReviewSnapshot } from "./review-contracts.ts"

export interface ReviewReader {
  readReviewOverview(continuation?: ReviewContinuation, signal?: AbortSignal): Promise<ReviewSnapshot>
  readFindingDetail(findingId: string, signal?: AbortSignal): Promise<FindingDetail>
  readFlagDetail(flagId: string, signal?: AbortSignal): Promise<FlagDetail>
}

export interface FlagDecisionWriter {
  decideFlag(flagId: string, verdict: FlagVerdict, signal?: AbortSignal): Promise<FlagDecisionReceipt>
}

export type ReviewGateway = ReviewReader & FlagDecisionWriter
