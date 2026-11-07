import type { WorkspaceReviewRepository } from "../lib/workspace-gateway.ts"

export type RepositoryReviewFilter = "all" | "pull-requests"

export function filterRepositoryReviews(
  repositories: readonly WorkspaceReviewRepository[],
  query: string,
  filter: RepositoryReviewFilter,
): WorkspaceReviewRepository[] {
  const search = query.trim().toLowerCase()
  return repositories.flatMap(repository => {
    const repositoryMatches = [repository.repositoryName, repository.shortName, repository.workspaceName, repository.checkoutPath]
      .some(value => value?.toLowerCase().includes(search))
    const activePullRequests = repository.pullRequests.filter(pull => pull.status === "Active")
    const pullRequests = repositoryMatches ? activePullRequests : activePullRequests.filter(pull =>
      [pull.title, pull.number === null ? null : `#${pull.number}`, pull.externalReference]
        .some(value => value?.toLowerCase().includes(search)))
    if (!repositoryMatches && pullRequests.length === 0) return []
    if (filter === "pull-requests" && pullRequests.length === 0) return []
    return [{ ...repository, pullRequests }]
  })
}
