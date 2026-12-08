import { page, type PageContext } from "@epic/web-ui/contracts"
import type { ReactNode } from "react"
import type { PullRequestIdentity, ReviewRecord } from "./review-contracts.ts"
import type { ReviewCollection } from "./findings.ts"
import { href, route } from "@epic/web-ui/router"

export const repositoriesRoute = route("workspace", "repositories")
export const pullRequestRoute = route("workspace", "repositories/:repositoryId/pull-requests/:provider/:organization/:nativeRepositoryId/:reference")
export const reviewRoute = route("workspace", "review")
export const flagsRoute = route("workspace", "review/flags")
export const archiveRoute = route("workspace", "review/archive")
export const findingRoute = route("workspace", "review/findings/:id")
export const archiveFindingRoute = route("workspace", "review/archive/findings/:id")
export const flagRoute = route("workspace", "review/flags/:id")

export const collectionRoutes = { findings: reviewRoute, flags: flagsRoute, archive: archiveRoute } satisfies Record<ReviewCollection, typeof reviewRoute | typeof flagsRoute | typeof archiveRoute>

export const repositoriesHref = href(repositoriesRoute, {})
export const reviewHref = href(reviewRoute, {})

export type ReviewLocation =
  | { page: "repositories" }
  | { page: "pull-request"; repositoryId: string; identity: PullRequestIdentity }
  | { page: "review"; collection: ReviewCollection; record: ReviewRecord | null }

export function reviewPages(render: (location: ReviewLocation, context: PageContext) => ReactNode) {
  const options = { needsWorkspace: true }
  const flags = href(collectionRoutes.flags, {})
  const archive = href(collectionRoutes.archive, {})
  return [
    page(repositoriesRoute, { ...options, nav: { label: "Repositories", href: repositoriesHref }, workspaceDestination: repositoriesHref }, render,
      (): ReviewLocation => ({ page: "repositories" })),
    page(pullRequestRoute, { ...options, workspaceDestination: repositoriesHref }, render,
      ({ repositoryId, provider, organization, nativeRepositoryId, reference }): ReviewLocation => ({
        page: "pull-request", repositoryId, identity: { repository: { provider, organization, nativeRepositoryId }, reference },
      })),
    page(collectionRoutes.findings, { ...options, nav: { label: "Reviews", href: reviewHref }, workspaceDestination: reviewHref }, render,
      (): ReviewLocation => ({ page: "review", collection: "findings", record: null })),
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
