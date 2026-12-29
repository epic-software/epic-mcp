import { useEffect, useState } from "react"
import type { PageSection } from "@epic/web-ui/chrome/section-menu"
import type { EpicFeature, EpicPage, ResolvedPage } from "../contracts/epic-module.ts"
import { navigateHash, routeView, useHash, type ViewId } from "@epic/web-ui/router"
import { settingsHref } from "../features/workspace/routes.ts"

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
  const entries = view.features.flatMap(feature => feature.enabled ? feature.pages.flatMap(({ nav }) => nav ? [nav] : []) : [])
    .sort((left, right) => left.order - right.order)
  // One entry can lie under another, as the local Index pages lie under the Index home. The deepest one that holds the page is the active one.
  const holding = entries.filter(nav => hash === nav.href || hash.startsWith(nav.href + "/"))
  const deepest = Math.max(...holding.map(nav => nav.href.length))
  return entries.map(nav => ({ ...nav, active: holding.includes(nav) && nav.href.length === deepest }))
}

export function pageSection(view: EpicView, page?: EpicPage): PageSection | undefined {
  const section = page?.section
  if (!section) return
  const pages = view.features.flatMap(feature => feature.enabled ? feature.pages : [])
  const entries = pages.flatMap(candidate => candidate.section?.id === section.id && candidate.section.entry
    ? [{ ...candidate.section.entry, active: candidate === page }] : [])
  return {
    label: pages.find(candidate => candidate.section?.id === section.id && candidate.nav)?.nav?.label ?? section.id,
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
  // Settings opens over a page. These are the last pages that are not Settings, and the view that showed the latest one.
  const [beforeSettings, setBeforeSettings] = useState<{ view: ViewId; pages: Partial<Record<ViewId, string>> }>({ view: initial.id, pages: {} })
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
    if (pageHash !== settingsHref) setBeforeSettings(({ pages }) => ({ view: active.id, pages: { ...pages, [active.id]: pageHash } }))
  }, [initialized, active.id, pageHash])

  return {
    active,
    pageHash,
    routes,
    /** The page that Back from Settings opens: the last page before it, or the start page of the app. */
    beforeSettings: beforeSettings.pages[beforeSettings.view] ?? (views.find(view => view.id === beforeSettings.view) ?? initial).home,
    /** A view comes back on its last page. Settings counts as one only if `keepSettings` says so. */
    select(view: ViewId, keepSettings: boolean) {
      const next = views.find(item => item.id === view)
      const last = routes[view] === settingsHref && !keepSettings ? beforeSettings.pages[view] : routes[view]
      if (next) navigateHash(last ?? next.home)
    },
    changeWorkspace(destinations: ReadonlyMap<string, string>) {
      const next: Partial<Record<ViewId, string>> = {}
      const pages: Partial<Record<ViewId, string>> = {}
      for (const view of views) {
        const destination = (hash: string) => destinations.get(hash) ?? resolvePage(view, hash)?.page.workspaceDestination ?? view.home
        const current = view.id === active.id ? pageHash : routes[view.id]
        if (current !== undefined) next[view.id] = destination(current)
        const before = beforeSettings.pages[view.id]
        if (before !== undefined) pages[view.id] = destination(before)
      }
      setRoutes(next)
      setBeforeSettings({ view: beforeSettings.view, pages })
      navigateHash(next[active.id] ?? active.home, true)
    },
  }
}
