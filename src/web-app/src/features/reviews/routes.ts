import { href, route } from "@epic/web-ui/router"

export const repositoriesRoute = route("workspace", "repositories")
export const pullRequestRoute = route("workspace", "repositories/:repositoryId/pull-requests/:provider/:organization/:nativeRepositoryId/:reference")
export const reviewRoute = route("workspace", "review")
export const flagsRoute = route("workspace", "review/flags")
export const archiveRoute = route("workspace", "review/archive")
export const findingRoute = route("workspace", "review/findings/:id")
export const archiveFindingRoute = route("workspace", "review/archive/findings/:id")
export const flagRoute = route("workspace", "review/flags/:id")

export const repositoriesHref = href(repositoriesRoute, {})
export const reviewHref = href(reviewRoute, {})
