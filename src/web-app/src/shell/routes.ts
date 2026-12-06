import { useEffect, useState, type ComponentType, type ReactNode } from "react"
import type { EpicFeature, EpicPage, PageContext } from "@epic/web-ui/contracts"
import { navigateHash, routeView, useHash, type ViewId } from "@epic/web-ui/router"

export type EpicView = {
  id: ViewId; title: string; home: string; features: readonly EpicFeature[]
  Scope?: ComponentType<{ context: PageContext; hash: string; children: ReactNode }>
}
type Resolution = { page: EpicPage; render: NonNullable<ReturnType<EpicPage["resolve"]>>; enabled: boolean }

export function resolvePage(view: EpicView, hash: string, reviewsAvailable: boolean): Resolution | undefined {
  for (const feature of view.features) {
    for (const page of feature.pages) {
      const render = page.resolve(hash)
      if (render) return { page, render, enabled: feature.requires !== "reviews" || reviewsAvailable }
    }
  }
}

export function useEpicRoutes(initialView: ViewId, views: readonly EpicView[], reviewsAvailable: boolean) {
  const initial = views.find(view => view.id === initialView) ?? views[0]
  const hash = useHash()
  const [routes, setRoutes] = useState<Partial<Record<ViewId, string>>>(() => ({
    [initial.id]: hash && (!routeView(hash) || routeView(hash) === initial.id) ? hash : initial.home,
  }))
  const [lastView, setLastView] = useState(initial.id)
  const [launchHash, setLaunchHash] = useState(hash)
  const [initialized, setInitialized] = useState(false)
  const active = (initialized ? views.find(view => view.id === routeView(hash)) : undefined)
    ?? views.find(view => view.id === lastView) ?? initial
  const pageHash = !initialized ? routes[initial.id] ?? initial.home : hash || active.home

  useEffect(() => {
    if (initialized) return
    const previousView = routeView(launchHash)
    if (!launchHash || (previousView && previousView !== initial.id)) navigateHash(initial.home, true)
    setLaunchHash("")
    setInitialized(true)
  }, [initialized, launchHash, initial.id, initial.home])
  useEffect(() => {
    if (!initialized) return
    setLastView(active.id)
    setRoutes(current => current[active.id] === pageHash ? current : { ...current, [active.id]: pageHash })
  }, [initialized, active.id, pageHash])

  return {
    active,
    pageHash,
    routes,
    select(view: ViewId) {
      const next = views.find(item => item.id === view)
      if (next) navigateHash(routes[view] ?? next.home)
    },
    changeWorkspace(destinations: ReadonlyMap<string, string>) {
      const next: Partial<Record<ViewId, string>> = {}
      for (const view of views) {
        const current = view.id === active.id ? pageHash : routes[view.id]
        if (current === undefined) continue
        next[view.id] = destinations.get(current) ?? resolvePage(view, current, reviewsAvailable)?.page.workspaceDestination?.(current) ?? view.home
      }
      setRoutes(next)
      navigateHash(next[active.id] ?? active.home, true)
    },
  }
}
