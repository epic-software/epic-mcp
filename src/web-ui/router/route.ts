import { useSyncExternalStore } from "react"

export const viewIds = ["workspace", "index", "designer"] as const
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

export function navigateHash(hash: string, replace = false) {
  if (window.location.hash === hash) return
  if (replace) {
    window.history.replaceState(window.history.state, "", hash)
    window.dispatchEvent(new Event("hashchange"))
  } else window.location.hash = hash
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
