import { flag, list, nullable, number, optional, shape, text, type Parser } from "@epic/web-ui/payload"
import type { PullRequestReviewReference } from "./review-membership.ts"
import type { PullRequestIdentity, PullRequestReviewDetails, RepositoryPullRequestDetail, RepositoryReviewCatalog } from "./review-contracts.ts"

type PullRequestSummary = RepositoryReviewCatalog["pullRequests"][number]
const pullRequestIdentity = shape<PullRequestIdentity>({
  repository: shape<PullRequestIdentity["repository"]>({ provider: text, organization: text, nativeRepositoryId: text }),
  reference: text,
})
export const pullRequestSummary = shape<PullRequestSummary>({
  identity: pullRequestIdentity,
  number: nullable(number),
  externalReference: nullable(text),
  title: nullable(text),
  createdBy: nullable(text),
  description: nullable(text),
  status: nullable(text),
  isDraft: nullable(flag),
  webUrl: nullable(text),
  observedAtUtc: text,
  isLocal: flag,
})
type CatalogRepository = Omit<RepositoryReviewCatalog, "reviewError">
const reviewCatalogPayload = shape<{ repositories: CatalogRepository[] }>({
  repositories: list(shape<CatalogRepository>({
    workspaceName: text,
    repositoryName: text,
    shortName: nullable(text),
    checkoutPath: nullable(text),
    repositoryId: text,
    loadError: nullable(text),
    pullRequests: list(pullRequestSummary),
  })),
})
export const reviewCatalog: Parser<{ repositories: CatalogRepository[] }> = (value, path) => {
  const { repositories } = reviewCatalogPayload(value, path)
  // Review membership is the only source of the UI's review error.
  return { repositories: repositories.map(({ workspaceName, repositoryName, shortName, checkoutPath, repositoryId, loadError, pullRequests }) =>
    ({ workspaceName, repositoryName, shortName, checkoutPath, repositoryId, loadError, pullRequests })) }
}
export const reviewMembership = shape<{ reviews: PullRequestReviewReference[] }>({
  reviews: list(shape<PullRequestReviewReference>({ repositoryId: text, identity: pullRequestIdentity })),
})

type Details = PullRequestReviewDetails
const pullRequestDetails = shape<Details>({
  summary: pullRequestSummary,
  createdBy: text,
  sourceBranch: text,
  targetBranch: text,
  description: nullable(text),
  mergeStatus: text,
  requiredApprovals: nullable(number),
  activeThreads: number,
  resolvedThreads: number,
  commentCount: number,
  commits: list(shape<Details["commits"][number]>({ id: text, author: text, comment: text })),
  changes: list(shape<Details["changes"][number]>({
    path: text,
    changeType: text,
    addedLines: nullable(number),
    modifiedLines: nullable(number),
    removedLines: nullable(number),
    webUrl: optional(nullable(text)),
    originalPath: optional(nullable(text)),
  })),
  reviewers: list(shape<Details["reviewers"][number]>({ displayName: text, isRequired: nullable(flag), vote: number })),
  policies: list(shape<Details["policies"][number]>({
    name: text, status: text, isBlocking: flag, note: optional(nullable(text)),
  })),
})
export const pullRequestDetail = shape<RepositoryPullRequestDetail>({
  repositoryId: text, repositoryName: text, details: pullRequestDetails, canOpenWorktree: optional(flag), worktreeUnavailableReason: optional(text),
})
