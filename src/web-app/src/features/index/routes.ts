import { page, type PageContext } from "@epic/web-ui/contracts"
import type { ReactNode } from "react"
import { href, route } from "@epic/web-ui/router"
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


export function indexPages(render: (route: IndexRoute, context: PageContext, hash: string) => ReactNode) {
  return [
    page(indexHome, {}, render),
    page(indexDetails, {}, render),
    page(indexSources, {}, render, params => ({ ...params, sources: true })),
    page(indexSource, {}, render, params => ({ ...params, sources: true })),
  ]
}
