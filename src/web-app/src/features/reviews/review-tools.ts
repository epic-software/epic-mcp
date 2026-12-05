import { errorMessage, openExternalLink, ToolError, type LinkBridge, type ToolBridge } from "@epic/web-ui/tools"
import { PayloadMismatch } from "@epic/web-ui/payload"
import type { WorkspaceReviewGateway } from "../../lib/workspace-gateway.ts"
import { pullRequestDetail, pullRequestSummary, reviewCatalog, reviewMembership } from "./pull-request-payloads.ts"
import { workspaceToolClient } from "../../lib/workspace-tool-client.ts"
import { ReviewDecisionRejected, ReviewWriteRejected } from "./review-gateway.ts"
import { mergeReviewMembership } from "./review-membership.ts"
import { findingCommentReceipt, findingDetail, findingIssueReceipt, findingIssueTarget, flagDecisionReceipt, flagDetail, reviewSnapshot } from "./review-payloads.ts"

function rejected<T>(operation: Promise<T>, ErrorType: new (message: string) => Error) {
  return operation.catch((error: unknown) => {
    if (error instanceof ToolError && error.kind === "write-rejected" && error.writeOutcome === "Rejected")
      throw new ErrorType(error.message)
    throw error
  })
}

export function createReviewTools(bridge: ToolBridge & LinkBridge, workspaceId?: string, reviewsAvailable = false): WorkspaceReviewGateway {
  const { scoped } = workspaceToolClient(bridge, workspaceId)
  return {
    openExternalLink: url => openExternalLink(bridge, url),
    decideFlag: (flagId, verdict, expectedRevisionId, signal) =>
      rejected(scoped("workspace_flag_decide", { flagId, verdict, expectedRevisionId }, flagDecisionReceipt, signal), ReviewDecisionRejected),
    postFindingComment: (command, signal) =>
      rejected(scoped("reviews_finding_comment_post", { ...command }, findingCommentReceipt, signal), ReviewWriteRejected),
    readFindingIssueTarget: (findingId, signal) => scoped("reviews_finding_issue_target", { findingId }, findingIssueTarget, signal),
    openFindingIssue: (command, signal) => rejected(scoped("reviews_finding_issue_open", { ...command }, findingIssueReceipt, signal), ReviewWriteRejected),
    readReviewOverview: (continuation = {}, signal) => scoped("workspace_findings_list", { ...continuation }, reviewSnapshot, signal),
    readFindingDetail: (findingId, signal) => scoped("reviews_finding_detail", { findingId }, (value, path) => {
      const detail = findingDetail(value, path)
      if (detail.summary.id !== findingId) throw new PayloadMismatch("summary.id must match the requested Finding")
      return detail
    }, signal),
    readFlagDetail: (flagId, signal) => scoped("reviews_flag_detail", { flagId }, flagDetail, signal),
    readReviewCatalog: async (signal) => {
      if (!reviewsAvailable) throw new Error("Enable the Reviews module to browse pull requests.")
      const [catalog, membership] = await Promise.all([
        scoped("reviews_catalog", {}, reviewCatalog, signal),
        scoped("reviews_list", {}, reviewMembership, signal).then(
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
    reviewPullRequest: (repositoryId, identity, signal) => scoped("reviews_pull_request_review", { repositoryId, identity }, pullRequestSummary, signal),
    readPullRequestDetail: (repositoryId, identity, signal) => scoped("reviews_pull_request_detail", { repositoryId, identity }, pullRequestDetail, signal),
  }
}
