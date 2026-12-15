import { useSyncExternalStore } from "react"

export const viewIds = ["workspace", "index", "designer", "backlog"] as const
export type ViewId = typeof viewIds[number]

export function isViewId(value: unknown): value is ViewId {
  return viewIds.some(id => id === value)
}
type PathKey<Path extends string> = Path extends `${infer First}/${infer Rest}` ? PathKey<First> | PathKey<Rest>
  : Path extends `:${infer Key}` ? Key : never
export type Route<View extends ViewId = ViewId, Path extends string = string> = Readonly<{ view: View; path: Path }>
export type RouteParams<P extends Route> = Record<PathKey<P["path"]>, string>

export function route<View extends ViewId, const Path extends string>(view: View, path: Path): Route<View, Path> {
  return { view, path }
}

export function href<P extends Route>(page: P, params: RouteParams<P>) {
  const values: Record<string, string> = params
  const path = page.path.split("/").map(segment => {
    if (!segment.startsWith(":")) return segment
    const value = values[segment.slice(1)]
    if (!value?.trim()) throw new Error("Missing route parameter " + segment + ".")
    return encodeURIComponent(value)
  }).join("/")
  return "#/" + page.view + (path ? "/" + path : "")
}

export function match<P extends Route>(page: P, hash: string): RouteParams<P> | undefined {
  const prefix = "#/" + page.view
  if (!page.path) return hash === prefix ? {} as RouteParams<P> : undefined
  if (!hash.startsWith(prefix + "/")) return
  const parts = hash.slice(prefix.length + 1).split("/")
  const pattern = page.path.split("/")
  if (parts.length !== pattern.length) return
  const params: Record<string, string> = {}
  for (const [index, segment] of pattern.entries()) {
    if (!segment.startsWith(":")) {
      if (segment !== parts[index]) return
      continue
    }
    try {
      const value = decodeURIComponent(parts[index])
      if (!value.trim()) return
      params[segment.slice(1)] = value
    } catch { return }
  }
  return params as RouteParams<P>
}

export function routeView(hash: string) {
  const id = /^#\/([^/]+)(?:\/|$)/.exec(hash)?.[1]
  return isViewId(id) ? id : undefined
}

function storedHashPosition(): number {
  const position: unknown = window.history.state?.epicHashPosition
  return typeof position === "number" ? position : 0
}

/** The position of this route, so the draft guard can revisit entries without creating new ones. */
export function hashHistoryPosition() {
  const navigation = (window as Window & { navigation?: { currentEntry: { index: number } | null } }).navigation
  const position = navigation?.currentEntry?.index
  return position !== undefined && position >= 0 ? position : storedHashPosition()
}

export function navigateHash(hash: string, replace = false) {
  if (window.location.hash === hash) return
  const previous = window.location.href
  const position = storedHashPosition()
  if (replace) window.history.replaceState({ ...window.history.state, epicHashPosition: position }, "", hash)
  else window.history.pushState({ epicHashPosition: position + 1 }, "", hash)
  window.dispatchEvent(new HashChangeEvent("hashchange", { oldURL: previous, newURL: window.location.href }))
}

/** Revisits the given route entry when it is different from the one the browser is on. */
export function revisitHash(hash: string, position: number) {
  const distance = position - hashHistoryPosition()
  if (distance) window.history.go(distance)
  else navigateHash(hash, true)
}

export function navigate<P extends Route>(page: P, params: RouteParams<P>) {
  navigateHash(href(page, params))
}

function subscribe(listener: () => void) {
  window.addEventListener("hashchange", listener)
  return () => window.removeEventListener("hashchange", listener)
}

export function useHash() {
  return useSyncExternalStore(subscribe, () => window.location.hash)
}
