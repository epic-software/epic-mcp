import { page, type PageContext } from "@epic/web-ui/contracts"
import type { ReactNode } from "react"
import { href, route } from "@epic/web-ui/router"
import type { IndexLocation } from "./index-navigation"

export const indexHome = route("index", "")
export const indexDetails = route("index", ":workspaceId/:shortKey")
export const indexSources = route("index", ":workspaceId/:shortKey/sources")
export const indexSource = route("index", ":workspaceId/:shortKey/sources/:documentId")

export function indexHref(location: IndexLocation) {
  switch (location.view) {
    case "home": return href(indexHome, {})
    case "index": return href(indexDetails, location)
    case "sources": return location.documentId
      ? href(indexSource, { ...location, documentId: location.documentId })
      : href(indexSources, location)
  }
}

export function indexPages(render: (location: IndexLocation, context: PageContext, hash: string) => ReactNode) {
  return [
    page(indexHome, {}, render, () => ({ view: "home" } as const)),
    page(indexDetails, {}, render, params => ({ view: "index", ...params } as const)),
    page(indexSources, {}, render, params => ({ view: "sources", ...params } as const)),
    page(indexSource, {}, render, params => ({ view: "sources", ...params } as const)),
  ]
}
