import { href, match, route } from "@epic/web-ui/router"
import type { IndexRoute } from "./index-navigation"

export const indexHome = route("index", "")
export const indexDetails = route("index", ":shortKey")
export const indexSources = route("index", ":shortKey/sources")
export const indexSource = route("index", ":shortKey/sources/:documentId")

export function indexHref({ shortKey, sources, documentId }: IndexRoute) {
  if (!shortKey) return href(indexHome, {})
  if (!sources) return href(indexDetails, { shortKey })
  return documentId ? href(indexSource, { shortKey, documentId }) : href(indexSources, { shortKey })
}

export function matchIndexRoute(hash: string): IndexRoute | undefined {
  if (match(indexHome, hash)) return {}
  const details = match(indexDetails, hash)
  if (details) return details
  const sources = match(indexSources, hash)
  if (sources) return { ...sources, sources: true }
  const source = match(indexSource, hash)
  if (source) return { shortKey: source.shortKey, sources: true, documentId: source.documentId }
}
