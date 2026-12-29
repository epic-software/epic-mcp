import { Activity, useCallback, useContext, useLayoutEffect, useMemo, useRef, useState, type ReactNode, type RefObject } from "react"
import type { EpicBridge, FeatureRequirement, PageContext } from "@epic/web-ui/contracts"
import { navigateHash, routeView, type ViewId } from "@epic/web-ui/router"
import { EpicChrome } from "@epic/web-ui/chrome/epic-chrome"
import { Drafts, DraftInteractionLocked, followPage, PageHome, PageNavigation } from "@epic/web-ui/chrome/leave-guard"
import { WorkspaceNavigation } from "@epic/web-ui/components/app-breadcrumbs"
import { WorkspaceUnavailable } from "../lib/workspace-unavailable"
import { Page, PageHeaderControls, PageSidebarProvider } from "@epic/web-ui/chrome/page"
import { useModelContext } from "@epic/web-ui/components/model-context"
import { epicModuleContext } from "../model-context"
import { ModuleErrorBoundary } from "@epic/web-ui/components/module-error-boundary"

import type { EpicLaunch } from "./launch"
import { enabledViews } from "./registry"
import { pageNavigation, pageSection, resolvePage, useEpicRoutes, type EpicView, type Resolution, type ViewFeature } from "./routes"
import type { ShellScopes } from "./scopes"
import { RegisterViewPicker, type ViewPicker } from "../lib/view-picker"
import { WorkspaceControls, WorkspaceDialogs } from "./workspace-controls"
import { settingsHref } from "../features/workspace/routes"
import { useWorkspaceLaunch } from "./workspace-launch"

export function EpicShell({ launch, scopes, bridge, addressPage, openPage, displayControl }: {
  launch: EpicLaunch
  /** The scopes of this launch. The handler of the launch result made them, and the handlers below end and replace them. */
  scopes: ShellScopes
  bridge: EpicBridge
  /** The page in the frame's address, on the first launch only. It opens in its own module when that is enabled; a later launch opens the module it names. */
  addressPage?: string
  /** Opens a page the host asks for. The shell sets it while it shows. */
  openPage: RefObject<(page: string) => void>
  displayControl?: ReactNode
}) {
  const views = useMemo(() => enabledViews(launch.enabledModules, { reviews: launch.reviewsAvailable }), [launch.enabledModules, launch.reviewsAvailable])
  if (!launch.module || !views.length) return <p className="p-6" role="status">
    No Epic app modules are enabled. Set <code>MCP_MODULES</code> to enable <code>workspace</code>, <code>index</code>, <code>designer</code>, or a comma-separated combination, then restart Epic.
  </p>
  const addressView = addressPage ? routeView(addressPage) : undefined
  const initialView = addressView && views.some(view => view.id === addressView) ? addressView : launch.module
  return <OpenedEpic launch={launch} scopes={scopes} bridge={bridge} initialView={initialView} views={views} openPage={openPage} displayControl={displayControl} />
}

function OpenedEpic({ launch, scopes, bridge, initialView, views, openPage, displayControl }: {
  launch: EpicLaunch; scopes: ShellScopes; bridge: EpicBridge; initialView: ViewId; views: EpicView[]; openPage: RefObject<(page: string) => void>; displayControl?: ReactNode
}) {
  const routes = useEpicRoutes(initialView, views)
  // A new page in the same view starts at the top. A module switch leaves the scroll position alone.
  const shownPage = useRef({ view: routes.active.id, hash: routes.pageHash })
  useLayoutEffect(() => {
    const shown = shownPage.current
    shownPage.current = { view: routes.active.id, hash: routes.pageHash }
    scopes.show(routes.active.id)
    if (shown.view === routes.active.id && shown.hash !== routes.pageHash) window.scrollTo({ top: 0, left: 0 })
  }, [routes.active.id, routes.pageHash, scopes])
  const [workspaceRevision, setWorkspaceRevision] = useState(0)
  const [viewPicker, setViewPicker] = useState<ViewPicker>()
  const reopenHome = useRef<() => void>(undefined)
  const registerHome = useCallback((open: (() => void) | undefined) => { reopenHome.current = open }, [])
  const workspaceDestinations = useRef(new Map<string, string>())
  const setWorkspaceDestination = useCallback((hash: string, destination: string) => {
    workspaceDestinations.current.set(hash, destination)
  }, [])
  const workspaceView = views.find(view => view.usesWorkspaceEntry)
  const { selection, linkContext, ...entryContext } = useWorkspaceLaunch({
    launch, bridge, visible: routes.active.usesWorkspaceEntry === true,
    visited: routes.active.usesWorkspaceEntry === true || (workspaceView !== undefined && routes.routes[workspaceView.id] !== undefined),
    guards: scopes.workspaceDrafts,
    onCommit(changed, discardDrafts, leftSetup) {
      if (scopes.commit({ changed, discardDrafts, leftSetup })) setWorkspaceRevision(revision => revision + 1)
      if (changed) {
        routes.changeWorkspace(workspaceDestinations.current)
        workspaceDestinations.current.clear()
      }
      if (leftSetup !== undefined && routes.active.usesWorkspaceEntry) navigateHash(routes.active.home, true)
    },
  })
  const { transition } = selection
  const { workspace, workspaces: available } = entryContext
  const displayedWorkspace = viewPicker?.navigation?.current ?? workspace
  const workspaceSelectionSource = selection.source ?? undefined
  useModelContext("module", epicModuleContext({
    module: routes.active.id, workspace: displayedWorkspace,
    selectionSource: displayedWorkspace?.id === workspace?.id ? workspaceSelectionSource : undefined,
    setup: routes.active.usesWorkspaceEntry && entryContext.workspaceEntry?.mode === "setup",
  }))
  const [leaving, setLeaving] = useState<{ view: ViewId; hash?: string; apply: () => void; labels: readonly string[] }>()
  const [discarded, setDiscarded] = useState<Partial<Record<ViewId, number>>>({})
  const leaveViewPage = (view: ViewId, apply: () => void) => {
    const hash = view === routes.active.id ? routes.pageHash : routes.routes[view]
    const labels = scopes.pageDrafts(view, hash)
    if (labels.length) setLeaving({ view, hash, apply, labels })
    else apply()
  }
  const leaveSettings = () => leaveViewPage(routes.active.id, () => navigateHash(routes.beforeSettings))
  const viewContext: Omit<PageContext, "active" | "leavePage" | "checkoutActions"> = {
    ...entryContext, workspaceSelectionSource, services: { bridge }, scopes: { launch: scopes.launch, workspace: scopes.workspace }, setWorkspaceDestination, leaveSettings,
    selectWorkspace: selection.select, holdWorkspaceSelection: selection.hold, openWithoutLinking: selection.openWithoutLinking,
  }
  const linking = transition.phase === "linking"
  const switching = linking && (transition.intent.kind === "open" || transition.intent.kind === "use-default")
  const blocked = linking || transition.phase === "confirming" || transition.phase === "guarding" || selection.holding
  const showWorkspaceLinks = viewPicker?.usesSharedWorkspace ?? true
  // Workspace setup has no pages to visit yet, and leaving it would drop the setup draft.
  const navigationContext: PageContext = { ...viewContext, active: true, checkoutActions: [], leavePage: apply => apply() }
  const showNavigation = routes.active.showsNavigation?.(navigationContext) ?? true
  const settings = workspaceView && (workspaceView.showsNavigation?.(navigationContext) ?? true)
    ? { href: settingsHref, active: routes.pageHash === settingsHref } : undefined
  const navigation = showNavigation ? pageNavigation(routes.active, routes.pageHash) : []
  const leavePage = (href: string) => {
    if (href === routes.pageHash) {
      if (href === settingsHref) leaveSettings()
      else if (href === routes.active.home && reopenHome.current) leaveViewPage(routes.active.id, reopenHome.current)
      return
    }
    // A page of no enabled module shows as not found in the open module, so it leaves the open page.
    const target = views.find(view => view.id === routeView(href)) ?? routes.active
    if (routes.routes[target.id] !== href) leaveViewPage(target.id, () => navigateHash(href))
    else navigateHash(href)
  }
  // A page the host asks for takes the exit of a page link. The open page stays as it is, a workspace change that asks
  // its own question goes first, and an open question about an earlier page gives way to the latest page.
  const asking = transition.phase === "guarding" || transition.phase === "confirming"
  useLayoutEffect(() => {
    openPage.current = page => {
      if (asking || page === routes.pageHash) return
      setLeaving(undefined)
      leavePage(page)
    }
    return () => { openPage.current = navigateHash }
  })
  // An unsaved edit in Settings stays easy to find: the Workspace view comes back on it.
  const selectView = (view: ViewId) => routes.select(view, scopes.pageDrafts(view, settingsHref).length > 0)
  const draftGuard = transition.phase === "guarding"
    ? { labels: transition.labels, action: "Switching workspaces", keep: selection.cancel, discard: selection.discard }
    : leaving && { labels: leaving.labels, action: "Leaving this page", keep: () => setLeaving(undefined), discard: () => {
      setLeaving(undefined)
      scopes.discardPage(leaving.view, leaving.hash)
      setDiscarded(current => ({ ...current, [leaving.view]: (current[leaving.view] ?? 0) + 1 }))
      leaving.apply()
    } }
  const sharedNavigation = available?.length ? {
    current: workspace, workspaces: available, onSelect: (id: string) => {
      const next = available.find(item => item.id === id)
      if (next && id !== workspace?.id) void selection.select(next)
    },
  } : undefined
  const picker = viewPicker ? viewPicker.navigation : sharedNavigation
  const workspaceNavigation = picker && { ...picker, disabled: blocked }
  return <RegisterViewPicker.Provider value={setViewPicker}><PageHome.Provider value={registerHome}>
    <WorkspaceNavigation.Provider value={workspaceNavigation}><PageNavigation.Provider value={leavePage}>
    <PageHeaderControls.Provider value={<WorkspaceControls workspace={workspace} linkContext={linkContext} canLinkWorkspaces={launch.canLinkWorkspaces}
      selection={selection} blocked={blocked} showWorkspaceLinks={showWorkspaceLinks} displayControl={displayControl} />}>
    <EpicChrome home={routes.active.home} modules={views} active={routes.active.id} navigation={navigation} settings={settings}
      onSelectModule={view => view === routes.active.id ? leavePage(routes.active.home) : selectView(view)} onNavigate={leavePage}>
      {views.map(view => {
        const active = view.id === routes.active.id
        const hash = active ? routes.pageHash : routes.routes[view.id]
        if (hash === undefined) return null
        const resolution = resolvePage(view, hash)
        const context: PageContext = {
          ...viewContext, active, leavePage: apply => leaveViewPage(view.id, apply),
          section: pageSection(view, resolution?.page),
          checkoutActions: view.features.flatMap(feature => feature.enabled ? feature.checkoutActions ?? [] : []),
          checkoutDetails: view.features.find(feature => feature.enabled && feature.checkoutDetails)?.checkoutDetails,
        }
        return <Activity key={view.id} mode={active ? "visible" : "hidden"}>
          <Drafts.Provider value={scopes.view(view.id)}><DraftInteractionLocked.Provider value={switching}>
            <div className="flex min-w-0 flex-1 flex-col" inert={switching} data-epic-module={view.id}
              data-workspace-id={workspace?.id} onClick={event => {
                const target = event.target instanceof Element ? event.target.closest("a[href]") : null
                if (!(target instanceof HTMLAnchorElement) || target.download || (target.target && target.target !== "_self")) return
                const href = target.getAttribute("href")
                if (href && routeView(href)) followPage(leavePage, href)(event)
              }}>
              <ModuleErrorBoundary key={workspaceRevision} name={view.title}>
                <PageSidebarProvider>
                  <FeatureScopes features={view.features} context={context} hash={hash} resolution={resolution}>
                    <RenderView key={discarded[view.id] ?? 0} view={view} resolution={resolution} context={context} />
                  </FeatureScopes>
                </PageSidebarProvider>
              </ModuleErrorBoundary>
            </div>
          </DraftInteractionLocked.Provider></Drafts.Provider>
        </Activity>
      })}
    </EpicChrome>
    </PageHeaderControls.Provider>
    <WorkspaceDialogs draftGuard={draftGuard} selection={selection} hasProject={Boolean(linkContext?.projectId)} />
  </PageNavigation.Provider></WorkspaceNavigation.Provider>
  </PageHome.Provider></RegisterViewPicker.Provider>
}

/** Feature scopes wrap the whole view, so their state outlives a page change within it. */
function FeatureScopes({ features, context, hash, resolution, children }: {
  features: readonly ViewFeature[]; context: PageContext; hash: string; resolution?: Resolution; children: ReactNode
}) {
  const [feature, ...rest] = features
  if (!feature) return children
  const inner = <FeatureScopes features={rest} context={context} hash={hash} resolution={resolution}>{children}</FeatureScopes>
  const { Scope } = feature
  return Scope && feature.enabled ? <Scope context={context} hash={hash} location={resolution?.feature === feature ? resolution.location : undefined}>{inner}</Scope> : inner
}

const requiredModules: Record<FeatureRequirement, string> = { reviews: "Reviews" }

function RenderView({ view, resolution: resolved, context }: { view: EpicView; resolution?: Resolution; context: PageContext }) {
  const navigate = useContext(PageNavigation)
  if (!resolved) return <Page title="Page not found">
    <p className="p-6">Page not found. <a className="underline hover:decoration-2" href={view.home} onClick={followPage(navigate, view.home)}>Go to {view.title} home</a></p>
  </Page>
  const { enabled, requires } = resolved.feature
  if (!enabled && requires) return <Page title={`Enable the ${requiredModules[requires]} module`}>
    <p className="p-6">Enable the {requiredModules[requires]} module to open this page.</p>
  </Page>
  if (!context.workspace && resolved.page.missingWorkspace) return resolved.page.missingWorkspace(context)
  if (!context.workspace && resolved.page.needsWorkspace) return <Page title={view.title}><div className="p-6"><WorkspaceUnavailable context={context} workspaceError={context.workspaceError} retry={context.retryWorkspace} /></div></Page>
  return resolved.render(context)
}
