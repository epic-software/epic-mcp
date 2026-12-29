import { errorMessage } from "@epic/web-features/errors"
import { openExternalLink, ToolError, type LinkBridge, type ToolBridge } from "../../tools/tool-client.ts"
import { PayloadMismatch, shape, text } from "@epic/web-ui/payload"
import { pullRequestDetail, pullRequestSummary, reviewCatalog, reviewMembership } from "./pull-request-payloads.ts"
import { workspaceToolClient } from "../../lib/workspace-tool-client.ts"
import { ReviewDecisionRejected, ReviewWriteRejected, type WorkspaceReviewGateway, type ReviewWorktreeCommands } from "./review-gateway.ts"
import { mergeReviewMembership } from "./review-membership.ts"
import { findingCommentReceipt, findingDetail, findingIssueReceipt, findingIssueTarget, flagDecisionReceipt, flagDetail, reviewSnapshot } from "./review-payloads.ts"

function rejected<T>(operation: Promise<T>, ErrorType: new (message: string) => Error) {
  return operation.catch((error: unknown) => {
    if (error instanceof ToolError && error.kind === "write-rejected" && error.writeOutcome === "Rejected")
      throw new ErrorType(error.message)
    throw error
  })
}

/** The parser of each Reviews tool the app calls. Every call below takes it from here. */
export const reviewParsers = {
  reviews_flag_decide: flagDecisionReceipt,
  reviews_finding_comment_post: findingCommentReceipt,
  reviews_finding_issue_target: findingIssueTarget,
  reviews_finding_issue_open: findingIssueReceipt,
  reviews_findings_list: reviewSnapshot,
  reviews_finding_detail: findingDetail,
  reviews_flag_detail: flagDetail,
  reviews_catalog: reviewCatalog,
  reviews_list: reviewMembership,
  reviews_pull_request_review: pullRequestSummary,
  reviews_pull_request_detail: pullRequestDetail,
  reviews_pull_request_worktree: shape<{ id: string }>({ id: text }),
}

export function createReviewTools(bridge: ToolBridge & LinkBridge, workspaceId?: string): WorkspaceReviewGateway & ReviewWorktreeCommands {
  const { scoped } = workspaceToolClient(bridge, reviewParsers, workspaceId)
  return {
    openExternalLink: url => openExternalLink(bridge, url),
    decideFlag: (flagId, verdict, expectedRevisionId, signal) =>
      rejected(scoped("reviews_flag_decide", { flagId, verdict, expectedRevisionId }, signal), ReviewDecisionRejected),
    postFindingComment: (command, signal) =>
      rejected(scoped("reviews_finding_comment_post", { ...command }, signal), ReviewWriteRejected),
    readFindingIssueTarget: (findingId, signal, confirmation) => scoped("reviews_finding_issue_target", confirmation
      ? { findingId, expectedRepositoryId: confirmation.confirmedRepositoryId, expectedVisibility: confirmation.confirmedVisibility }
      : { findingId }, signal),
    openFindingIssue: (command, signal) => rejected(scoped("reviews_finding_issue_open", { ...command }, signal), ReviewWriteRejected),
    readReviewOverview: (continuation = {}, signal) => scoped("reviews_findings_list", { ...continuation }, signal),
    readFindingDetail: (findingId, signal) => scoped("reviews_finding_detail", { findingId }, signal, detail => {
      if (detail.summary.id !== findingId) throw new PayloadMismatch("summary.id must match the requested Finding")
    }),
    readFlagDetail: (flagId, signal) => scoped("reviews_flag_detail", { flagId }, signal),
    readReviewCatalog: async (signal) => {
      const [catalog, membership] = await Promise.all([
        scoped("reviews_catalog", {}, signal),
        scoped("reviews_list", {}, signal).then(
          result => ({ reviews: result.reviews, reviewError: undefined }),
          error => {
            if (signal?.aborted) throw error
            return { reviews: [], reviewError: errorMessage(error, "Could not load review status.") }
          },
        ),
      ])
      const repositories = mergeReviewMembership(catalog.repositories, membership.reviews)
      return membership.reviewError ? repositories.map(repository => ({ ...repository, reviewError: membership.reviewError })) : repositories
    },
    reviewPullRequest: (repositoryId, identity, signal) => scoped("reviews_pull_request_review", { repositoryId, identity }, signal),
    readPullRequestDetail: (repositoryId, identity, signal) => scoped("reviews_pull_request_detail", { repositoryId, identity }, signal),
    openPullRequestWorktree: (repositoryId, identity, signal) =>
      scoped("reviews_pull_request_worktree", { repositoryId, identity }, signal, undefined, 8 * 60_000),
  }
}
