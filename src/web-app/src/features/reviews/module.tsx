import { page, type EpicFeature, type PageContext } from "@epic/web-ui/contracts"
import { ReviewsView } from "./reviews-view"
import { archiveRoute, findingRoute, flagRoute, flagsRoute, pullRequestRoute, repositoriesRoute, reviewRoute, repositoriesHref, reviewHref } from "./routes"
import { collectionHref, parseReviewRoute } from "./finding-navigation"

const render = (_: object, context: PageContext, hash: string) => <ReviewsView context={context} hash={hash} />
const workspaceDestination = (hash: string) => collectionHref(parseReviewRoute(hash)?.collection ?? "findings")

export const reviewsFeature: EpicFeature = {
  id: "reviews", view: "workspace", requires: "reviews",
  pages: [
    page(repositoriesRoute, { needsWorkspace: true, nav: { label: "Repositories", href: repositoriesHref }, workspaceDestination: () => repositoriesHref }, render),
    page(pullRequestRoute, { needsWorkspace: true, workspaceDestination: () => repositoriesHref }, render),
    page(reviewRoute, { needsWorkspace: true, nav: { label: "Review", href: reviewHref }, workspaceDestination }, render),
    page(flagsRoute, { needsWorkspace: true, workspaceDestination }, render),
    page(archiveRoute, { needsWorkspace: true, workspaceDestination }, render),
    page(findingRoute, { needsWorkspace: true, workspaceDestination }, render),
    page(flagRoute, { needsWorkspace: true, workspaceDestination }, render),
  ],
}
