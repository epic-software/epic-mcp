import type { FindingCommentReceipt, FindingIssueReceipt, FindingIssueConfirmation, FindingIssueTarget, OpenFindingIssue, PostFindingComment, FindingDetail, FlagDecisionReceipt, FlagDetail, FlagVerdict, PullRequestIdentity, RepositoryPullRequestDetail, RepositoryReviewCatalog, ReviewContinuation, ReviewSnapshot } from "./review-contracts.ts"

export interface ReviewReader {
  readReviewOverview(continuation?: ReviewContinuation, signal?: AbortSignal): Promise<ReviewSnapshot>
  readFindingDetail(findingId: string, signal?: AbortSignal): Promise<FindingDetail>
  readFlagDetail(flagId: string, signal?: AbortSignal): Promise<FlagDetail>
}

export class ReviewWriteRejected extends Error {}
export class ReviewDecisionRejected extends ReviewWriteRejected {}

interface FlagDecisionWriter {
  decideFlag(flagId: string, verdict: FlagVerdict, expectedRevisionId: string, signal?: AbortSignal): Promise<FlagDecisionReceipt>
}

interface FindingCommentWriter {
  postFindingComment(command: PostFindingComment, signal?: AbortSignal): Promise<FindingCommentReceipt>
}

interface FindingIssueWriter {
  readFindingIssueTarget(findingId: string, signal?: AbortSignal, confirmation?: FindingIssueConfirmation): Promise<FindingIssueTarget>
  openFindingIssue(command: OpenFindingIssue, signal?: AbortSignal): Promise<FindingIssueReceipt>
}

export type ReviewGateway = ReviewReader & FlagDecisionWriter & FindingCommentWriter & FindingIssueWriter

/** The Reviews operations the Workspace view offers: the review feed, pull request reviews and host links. */
export interface WorkspaceReviewGateway extends ReviewGateway {
  openExternalLink(url: string): Promise<void>
  readReviewCatalog(signal?: AbortSignal): Promise<RepositoryReviewCatalog[]>
  readPullRequestDetail(repositoryId: string, identity: PullRequestIdentity, signal?: AbortSignal): Promise<RepositoryPullRequestDetail>
  reviewPullRequest(repositoryId: string, identity: PullRequestIdentity, signal?: AbortSignal): Promise<RepositoryReviewCatalog["pullRequests"][number]>
}

export interface ReviewWorktreeCommands {
  openPullRequestWorktree(repositoryId: string, identity: PullRequestIdentity, signal?: AbortSignal): Promise<{ id: string }>
}
