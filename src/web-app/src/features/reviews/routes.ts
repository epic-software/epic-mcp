import { page, type PageContext } from "@epic/web-ui/contracts"
import type { ReactNode } from "react"
import type { PullRequestIdentity, ReviewRecord } from "./review-contracts.ts"
import type { ReviewCollection } from "./findings.ts"
import { href, route } from "@epic/web-ui/router"

export const pullRequestsRoute = route("workspace", "repositories/pull-requests")
export const pullRequestRoute = route("workspace", "repositories/:repositoryId/pull-requests/:provider/:organization/:nativeRepositoryId/:reference")
export const reviewRoute = route("workspace", "review")
export const checkoutReviewRoute = route("workspace", "review/checkout/:repositoryId/:branch")
const repositoryReviewRoute = route("workspace", "review/checkout/:repositoryId")
export const flagsRoute = route("workspace", "review/flags")
export const archiveRoute = route("workspace", "review/archive")
export const findingRoute = route("workspace", "review/findings/:id")
export const archiveFindingRoute = route("workspace", "review/archive/findings/:id")
export const flagRoute = route("workspace", "review/flags/:id")

export const collectionRoutes = { findings: reviewRoute, flags: flagsRoute, archive: archiveRoute } satisfies Record<ReviewCollection, typeof reviewRoute | typeof flagsRoute | typeof archiveRoute>

export const pullRequestsHref = href(pullRequestsRoute, {})
export const checkoutReviewsHref = (repositoryId: string, branch: string | null) => branch === null
  ? href(repositoryReviewRoute, { repositoryId }) : href(checkoutReviewRoute, { repositoryId, branch })
export const reviewHref = href(reviewRoute, {})

export type ReviewLocation =
  | { page: "repositories" }
  | { page: "pull-request"; repositoryId: string; identity: PullRequestIdentity }
  | { page: "review"; collection: ReviewCollection; record: ReviewRecord | null; checkout?: { repositoryId: string; branch?: string } }

export function reviewPages(render: (location: ReviewLocation, context: PageContext) => ReactNode) {
  const options = { needsWorkspace: true }
  const flags = href(collectionRoutes.flags, {})
  const archive = href(collectionRoutes.archive, {})
  return [
    page(pullRequestsRoute, { ...options, section: { id: "repositories", entry: { label: "Pull requests", href: pullRequestsHref, order: 20 } }, workspaceDestination: pullRequestsHref }, render,
      (): ReviewLocation => ({ page: "repositories" })),
    page(pullRequestRoute, { ...options, section: { id: "repositories" }, workspaceDestination: pullRequestsHref }, render,
      ({ repositoryId, provider, organization, nativeRepositoryId, reference }): ReviewLocation => ({
        page: "pull-request", repositoryId, identity: { repository: { provider, organization, nativeRepositoryId }, reference },
      })),
    page(collectionRoutes.findings, { ...options, nav: { label: "Reviews", href: reviewHref, order: 20 }, workspaceDestination: reviewHref }, render,
      (): ReviewLocation => ({ page: "review", collection: "findings", record: null })),
    page(checkoutReviewRoute, { ...options, workspaceDestination: reviewHref }, render,
      (checkout): ReviewLocation => ({ page: "review", collection: "findings", record: null, checkout })),
    page(repositoryReviewRoute, { ...options, workspaceDestination: reviewHref }, render,
      (checkout): ReviewLocation => ({ page: "review", collection: "findings", record: null, checkout })),
    page(collectionRoutes.flags, { ...options, workspaceDestination: flags }, render,
      (): ReviewLocation => ({ page: "review", collection: "flags", record: null })),
    page(collectionRoutes.archive, { ...options, workspaceDestination: archive }, render,
      (): ReviewLocation => ({ page: "review", collection: "archive", record: null })),
    page(findingRoute, { ...options, workspaceDestination: reviewHref }, render,
      ({ id }): ReviewLocation => ({ page: "review", collection: "findings", record: { kind: "Finding", id } })),
    page(archiveFindingRoute, { ...options, workspaceDestination: archive }, render,
      ({ id }): ReviewLocation => ({ page: "review", collection: "archive", record: { kind: "Finding", id } })),
    page(flagRoute, { ...options, workspaceDestination: flags }, render,
      ({ id }): ReviewLocation => ({ page: "review", collection: "flags", record: { kind: "Flag", id } })),
  ]
}
