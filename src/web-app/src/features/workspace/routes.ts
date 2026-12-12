import { href, route } from "@epic/web-ui/router"

export const changesRoute = route("workspace", "changes")
export const repositoriesRoute = route("workspace", "repositories")
export const worktreeRoute = route("workspace", "repositories/:repositoryId/worktrees/:worktreeId")
export const mainActivityRoute = route("workspace", "repositories/main-activity")
export const repositoriesHref = href(repositoriesRoute, {})
export const mainActivityHref = href(mainActivityRoute, {})
export const worktreeHref = (repositoryId: string, worktreeId: string) => href(worktreeRoute, { repositoryId, worktreeId })
export const settingsRoute = route("workspace", "settings")
export const settingsHref = href(settingsRoute, {})
