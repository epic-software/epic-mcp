import { navigationEntry, page, type EpicPage, type PageContext } from "../../contracts/epic-module.ts"
import type { ReactNode } from "react"
import { href, route } from "@epic/web-ui/router"
import type { IndexLocation } from "@epic/web-features/knowledge-index/navigation"
import type { IndexStorage } from "./index-storage"

export const indexHome = route("index", "")
export const indexDetails = route("index", ":workspaceId/:shortKey")
export const indexSources = route("index", ":workspaceId/:shortKey/sources")
export const indexSource = route("index", ":workspaceId/:shortKey/sources/:documentId")
export const localIndexHome = route("index", "local")
export const localIndexDetails = route("index", "local/:workspaceId/:shortKey")
export const localIndexSources = route("index", "local/:workspaceId/:shortKey/sources")
export const localIndexSource = route("index", "local/:workspaceId/:shortKey/sources/:documentId")

const localHome = href(localIndexHome, {})

/** The storage an Index address names. An address that names none shows the installation's own storage. */
export function indexStorage(hash: string): IndexStorage | undefined {
  return hash === localHome || hash.startsWith(localHome + "/") ? "local" : undefined
}

export function indexHref(location: IndexLocation, storage?: IndexStorage) {
  const local = storage === "local"
  switch (location.view) {
    case "home": return local ? localHome : href(indexHome, {})
    case "index": return href(local ? localIndexDetails : indexDetails, location)
    case "sources": return location.documentId
      ? href(local ? localIndexSource : indexSource, { ...location, documentId: location.documentId })
      : href(local ? localIndexSources : indexSources, location)
  }
}

type Render = (location: IndexLocation, context: PageContext, hash: string) => ReactNode

/** The pages of the installation's own storage. */
export function indexPages(render: Render) {
  return [
    page(indexHome, {}, render, () => ({ view: "home" } as const)),
    page(indexDetails, {}, render, params => ({ view: "index", ...params } as const)),
    page(indexSources, {}, render, params => ({ view: "sources", ...params } as const)),
    page(indexSource, {}, render, params => ({ view: "sources", ...params } as const)),
  ]
}

/**
 * What a connected installation adds to Index: an entry in the top navigation for the indexes on the host, whose
 * pages are the ones above, and the pages of the indexes on this PC with an entry of their own. These pages resolve
 * before the ones above: no workspace has the ID "local", so an address that starts with it never names an index of
 * the installation's own storage.
 */
export function connectedIndexPages(render: Render): EpicPage[] {
  // Another workspace has other indexes, and its dashboard in the same storage is where the person continues.
  const options = { workspaceDestination: localHome }
  return [
    navigationEntry({ label: "Connected indexes", href: href(indexHome, {}), order: 10 }),
    page(localIndexHome, { ...options, nav: { label: "Local indexes", href: localHome, order: 20 } }, render, () => ({ view: "home" } as const)),
    page(localIndexDetails, options, render, params => ({ view: "index", ...params } as const)),
    page(localIndexSources, options, render, params => ({ view: "sources", ...params } as const)),
    page(localIndexSource, options, render, params => ({ view: "sources", ...params } as const)),
  ]
}
