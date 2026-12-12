import { useEffect, useState } from "react"
import type { EpicFeature, EpicPage, PageSection, ResolvedPage } from "@epic/web-ui/contracts"
import { navigateHash, routeView, useHash, type ViewId } from "@epic/web-ui/router"

export type ViewFeature = EpicFeature & { enabled: boolean }
export type EpicView = { id: ViewId; title: string; home: string; usesWorkspaceEntry?: boolean; showsNavigation?: EpicFeature["showsNavigation"]; features: readonly ViewFeature[] }
export type Resolution = ResolvedPage & { page: EpicPage; feature: ViewFeature }

export function resolvePage(view: EpicView, hash: string): Resolution | undefined {
  for (const feature of view.features) {
    for (const page of feature.pages) {
      const resolved = page.resolve(hash)
      if (resolved) return { page, ...resolved, feature }
    }
  }
}

export function pageNavigation(view: EpicView, hash: string) {
  return view.features.flatMap(feature => feature.enabled ? feature.pages.flatMap(({ nav }) => nav ? [nav] : []) : [])
    .sort((left, right) => left.order - right.order)
    .map(nav => ({ ...nav, active: hash === nav.href || hash.startsWith(nav.href + "/") }))
}

export function pageSection(view: EpicView, page?: EpicPage): PageSection | undefined {
  const section = page?.section
  if (!section) return
  const pages = view.features.flatMap(feature => feature.enabled ? feature.pages : [])
  const entries = pages.flatMap(candidate => candidate.section?.id === section.id && candidate.section.entry
    ? [{ ...candidate.section.entry, active: candidate === page }] : [])
  return {
    label: pages.find(candidate => candidate.section?.id === section.id && candidate.section.label)?.section?.label ?? section.id,
    items: entries.sort((left, right) => left.order - right.order),
  }
}

export function useEpicRoutes(initialView: ViewId, views: readonly EpicView[]) {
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
        next[view.id] = destinations.get(current) ?? resolvePage(view, current)?.page.workspaceDestination ?? view.home
      }
      setRoutes(next)
      navigateHash(next[active.id] ?? active.home, true)
    },
  }
}
