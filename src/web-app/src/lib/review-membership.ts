import type { PullRequestIdentity, RepositoryReviewCatalog } from "./workspace-gateway.ts"
import { pullRequestKey } from "../viewmodels/pull-request-detail.ts"

export interface PullRequestReviewReference { repositoryId: string; identity: PullRequestIdentity }

export function mergeReviewMembership(repositories: RepositoryReviewCatalog[], reviews: PullRequestReviewReference[]): RepositoryReviewCatalog[] {
  const retained = new Set(reviews.map(review => JSON.stringify([review.repositoryId, pullRequestKey(review.identity)])))
  return repositories.map(repository => ({ ...repository, pullRequests: repository.pullRequests.map(pull => ({
    ...pull, isLocal: retained.has(JSON.stringify([repository.repositoryId, pullRequestKey(pull.identity)])),
  })) }))
}
