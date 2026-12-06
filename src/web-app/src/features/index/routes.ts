import { href, match, route } from "@epic/web-ui/router"
import type { IndexRoute } from "./index-navigation"

export const indexHome = route("index", "")
export const indexDetails = route("index", ":workspaceId/:shortKey")
export const indexSources = route("index", ":workspaceId/:shortKey/sources")
export const indexSource = route("index", ":workspaceId/:shortKey/sources/:documentId")

export function indexHref({ workspaceId, shortKey, sources, documentId }: IndexRoute) {
  if (!workspaceId || !shortKey) return href(indexHome, {})
  if (!sources) return href(indexDetails, { workspaceId, shortKey })
  return documentId ? href(indexSource, { workspaceId, shortKey, documentId }) : href(indexSources, { workspaceId, shortKey })
}

export function matchIndexRoute(hash: string): IndexRoute | undefined {
  if (match(indexHome, hash)) return {}
  const details = match(indexDetails, hash)
  if (details) return details
  const sources = match(indexSources, hash)
  if (sources) return { ...sources, sources: true }
  const source = match(indexSource, hash)
  if (source) return { ...source, sources: true }
}
