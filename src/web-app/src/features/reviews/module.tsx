import { page, type EpicFeature } from "@epic/web-ui/contracts"
import { ReviewsView, WorkspaceReviewScope, type ReviewLocation } from "./reviews-view"
import { archiveFindingRoute, archiveRoute, findingRoute, flagRoute, flagsRoute, pullRequestRoute, repositoriesRoute, reviewRoute, repositoriesHref, reviewHref } from "./routes"
import { collectionHref, parseReviewRoute } from "./finding-navigation"

const render = (location: ReviewLocation) => <ReviewsView location={location} />
const workspaceDestination = (hash: string) => collectionHref(parseReviewRoute(hash)?.collection ?? "findings")

export const reviewsFeature: EpicFeature = {
  id: "reviews", view: "workspace", requires: "reviews", Scope: WorkspaceReviewScope,
  pages: [
    page(repositoriesRoute, { needsWorkspace: true, nav: { label: "Repositories", href: repositoriesHref }, workspaceDestination: () => repositoriesHref },
      () => render({ page: "repositories" })),
    page(pullRequestRoute, { needsWorkspace: true, workspaceDestination: () => repositoriesHref },
      ({ repositoryId, provider, organization, nativeRepositoryId, reference }) => render({
        page: "pull-request", repositoryId, identity: { repository: { provider, organization, nativeRepositoryId }, reference },
      })),
    page(reviewRoute, { needsWorkspace: true, nav: { label: "Review", href: reviewHref }, workspaceDestination },
      () => render({ page: "review", collection: "findings", record: null })),
    page(flagsRoute, { needsWorkspace: true, workspaceDestination }, () => render({ page: "review", collection: "flags", record: null })),
    page(archiveRoute, { needsWorkspace: true, workspaceDestination }, () => render({ page: "review", collection: "archive", record: null })),
    page(findingRoute, { needsWorkspace: true, workspaceDestination },
      ({ id }) => render({ page: "review", collection: "findings", record: { kind: "Finding", id } })),
    page(archiveFindingRoute, { needsWorkspace: true, workspaceDestination },
      ({ id }) => render({ page: "review", collection: "archive", record: { kind: "Finding", id } })),
    page(flagRoute, { needsWorkspace: true, workspaceDestination },
      ({ id }) => render({ page: "review", collection: "flags", record: { kind: "Flag", id } })),
  ],
}
