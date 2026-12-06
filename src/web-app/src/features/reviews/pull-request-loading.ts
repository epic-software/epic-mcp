import type { PullRequestIdentity, RepositoryReviewCatalog } from "./review-contracts.ts"
import type { WorkspaceReviewGateway } from "./review-gateway.ts"

export interface PullRequestSelection {
  repositoryId: string
  repositoryName: string
  summary: RepositoryReviewCatalog["pullRequests"][number]
}

export async function loadPullRequestDetail(gateway: Pick<WorkspaceReviewGateway, "reviewPullRequest" | "readPullRequestDetail">,
  repositoryId: string, identity: PullRequestIdentity, retain: boolean, signal: AbortSignal) {
  signal.throwIfAborted()
  if (retain) {
    const reviewed = await gateway.reviewPullRequest(repositoryId, identity, signal)
    identity = reviewed.identity
  }
  // Leaving the page must not start a second request after retention finishes.
  signal.throwIfAborted()
  return gateway.readPullRequestDetail(repositoryId, identity, signal)
}
