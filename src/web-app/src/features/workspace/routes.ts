import { href, route } from "@epic/web-ui/router"

export const changesRoute = route("workspace", "changes")
export const settingsRoute = route("workspace", "settings")
export const settingsHref = href(settingsRoute, {})
