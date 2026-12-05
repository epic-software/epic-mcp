import type { PullRequestGateway, RepositoryReviewCatalog } from "./workspace-gateway.ts"

export interface PullRequestSelection {
  repositoryId: string
  repositoryName: string
  summary: RepositoryReviewCatalog["pullRequests"][number]
}

export async function retainPullRequest(gateway: Pick<PullRequestGateway, "reviewPullRequest">, selection: PullRequestSelection): Promise<PullRequestSelection> {
  if (selection.summary.isLocal) return selection
  const summary = await gateway.reviewPullRequest(selection.repositoryId, selection.summary.identity)
  return { ...selection, summary: { ...summary, isLocal: true } }
}
