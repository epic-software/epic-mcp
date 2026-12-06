import { Activity, useCallback, useContext, useEffect, useEffectEvent, useLayoutEffect, useMemo, useRef, useState, type ReactNode } from "react"
import type { EpicBridge, FeatureRequirement, PageContext, WorkspaceEntry, WorkspaceIdentity } from "@epic/web-ui/contracts"
import { navigateHash, routeView, type ViewId } from "@epic/web-ui/router"
import { useToolRead } from "@epic/web-ui/tool-read"
import { EpicChrome } from "@epic/web-ui/chrome/epic-chrome"
import { activeDrafts, DraftInteractionLocked, followPage, PageHome, PageNavigation } from "@epic/web-ui/chrome/leave-guard"
import { WorkspaceNavigation } from "@epic/web-ui/components/app-breadcrumbs"
import { WorkspaceUnavailable } from "../lib/workspace-unavailable"
import { Page } from "@epic/web-ui/chrome/page"
import { Button } from "@epic/web-ui/components/button"
import { Dialog, DialogContent, DialogDescription, DialogFooter, DialogHeader, DialogTitle } from "@epic/web-ui/components/dialog"
import { ModuleErrorBoundary } from "@epic/web-ui/components/module-error-boundary"

import { workspaceToolClient } from "../lib/workspace-tool-client"
import { createWorkspaceLinkTools } from "./workspace-links"
import { launchParsers, type EpicLaunch } from "./launch"
import { enabledViews } from "./registry"
import { resolvePage, useEpicRoutes, type EpicView, type Resolution, type ViewFeature } from "./routes"
import { RegisterViewPicker, type ViewPicker } from "../lib/view-picker"
import { initialWorkspace, useWorkspaceSelection } from "./workspace-selection"

export function EpicShell({ launch, bridge, displayControl }: { launch: EpicLaunch; bridge: EpicBridge; displayControl?: ReactNode }) {
  const views = useMemo(() => enabledViews(launch.enabledModules, { reviews: launch.reviewsAvailable }), [launch.enabledModules, launch.reviewsAvailable])
  if (!launch.module || !views.length) return <p className="p-6" role="status">
    No Epic app modules are enabled. Set <code>MCP_MODULES</code> to enable <code>workspace</code>, <code>index</code>, <code>designer</code>, or a comma-separated combination, then restart Epic.
  </p>
  return <OpenedEpic launch={launch} bridge={bridge} initialView={launch.module} views={views} displayControl={displayControl} />
}

function OpenedEpic({ launch, bridge, initialView, views, displayControl }: {
  launch: EpicLaunch; bridge: EpicBridge; initialView: ViewId; views: EpicView[]; displayControl?: ReactNode
}) {
  const routes = useEpicRoutes(initialView, views)
  // A new page in the same view starts at the top. A module switch leaves the scroll position alone.
  const shownPage = useRef({ view: routes.active.id, hash: routes.pageHash })
  useLayoutEffect(() => {
    const shown = shownPage.current
    shownPage.current = { view: routes.active.id, hash: routes.pageHash }
    if (shown.view === routes.active.id && shown.hash !== routes.pageHash) window.scrollTo({ top: 0, left: 0 })
  }, [routes.active.id, routes.pageHash])
  const launchTools = useMemo(() => workspaceToolClient(bridge, launchParsers), [bridge])
  const gateway = useMemo(() => createWorkspaceLinkTools(bridge), [bridge])
  const context = launch.workspaceEntry?.context ?? launch.workspaceContext
  // A launch error describes the launch selection only. Once the user opens another workspace, the entry is read
  // for that workspace by id, so a stale thread link or project default is not resolved again.
  const [recoveredWorkspaceId, setRecoveredWorkspaceId] = useState<string>()
  const launchError = recoveredWorkspaceId === undefined ? launch.workspaceError : undefined
  const needsWorkspaceEntry = !launch.workspaceEntry && !launchError
    && (routes.active.id === "workspace" || routes.routes.workspace !== undefined)
  const requestedWorkspaceId = recoveredWorkspaceId ?? launch.workspaceId
  const workspaceRead = useToolRead(needsWorkspaceEntry ? ["workspace_open", context, requestedWorkspaceId] : null, signal => launchTools.call("workspace_open", {
    ...(context && { context }), ...(requestedWorkspaceId && { workspaceId: requestedWorkspaceId }),
  }, signal))
  const entry = launch.workspaceEntry ?? workspaceRead.data
  const catalog = entry?.workspaces ?? launch.workspaces
  const [registered, setRegistered] = useState<WorkspaceIdentity[]>([])
  const addWorkspace = useCallback((workspace: WorkspaceIdentity) => {
    setRegistered(current => [...current.filter(item => item.id !== workspace.id), workspace])
  }, [])
  const [workspaceRevision, setWorkspaceRevision] = useState(0)
  const [viewPicker, setViewPicker] = useState<ViewPicker>()
  const reopenHome = useRef<() => void>(undefined)
  const registerHome = useCallback((open: (() => void) | undefined) => { reopenHome.current = open }, [])
  const workspaces = registered.length ? [...(catalog ?? []), ...registered.filter(item => !catalog?.some(workspace => workspace.id === item.id))] : catalog
  const workspaceDestinations = useRef(new Map<string, string>())
  const setWorkspaceDestination = useCallback((hash: string, destination: string) => {
    workspaceDestinations.current.set(hash, destination)
  }, [])
  const linkContext = entry?.context ?? context
  const canLinkWorkspaces = launch.canLinkWorkspaces
  const selection = useWorkspaceSelection({
    initial: {
      workspace: launch.workspaceEntry?.workspace ?? launch.workspaces?.find(item => item.id === launch.workspaceId),
      source: launch.workspaceEntry?.selectionSource ?? launch.selectionSource,
      opened: false, transition: { phase: "idle" },
    },
    context: canLinkWorkspaces ? linkContext : undefined,
    workspaces,
    gateway,
    guards: activeDrafts,
    onCommit: (changed, committed) => {
      if (changed) {
        setWorkspaceRevision(revision => revision + 1)
        routes.changeWorkspace(workspaceDestinations.current)
        workspaceDestinations.current.clear()
      }
      if (routes.active.id === "workspace" && entry?.mode === "setup") {
        navigateHash(routes.active.home, true)
      }
      if (committed && (launch.workspaceError || (!entry && committed.id !== requestedWorkspaceId))) setRecoveredWorkspaceId(committed.id)
    },
  })
  const { transition } = selection
  const adoptEntry = selection.adoptEntry
  useEffect(() => {
    if (entry?.mode === "workspace" && entry.workspace) adoptEntry(entry.workspace, entry.selectionSource ?? undefined)
  }, [adoptEntry, entry])
  // Opening an unlinked chat on the only workspace links it, as before the shell. Explicit and inherited selections stay as they are.
  const unlinkedWorkspace = entry?.mode === "workspace" && entry.context && !entry.selectionSource ? entry.workspace : undefined
  const linkLaunchSelection = useEffectEvent(selection.linkLaunchSelection)
  const selectedWorkspaceId = selection.workspace?.id
  const activeView = routes.active.id
  useEffect(() => {
    if (activeView === "workspace" && unlinkedWorkspace && unlinkedWorkspace.id === selectedWorkspaceId) linkLaunchSelection(unlinkedWorkspace)
  }, [activeView, selectedWorkspaceId, unlinkedWorkspace])
  const [leaving, setLeaving] = useState<{ view: ViewId; apply: () => void; labels: readonly string[] }>()
  const [discarded, setDiscarded] = useState<Partial<Record<ViewId, number>>>({})
  const workspace = workspaces?.find(item => item.id === selection.workspace?.id) ?? selection.workspace
  const available = workspace && !workspaces?.some(item => item.id === workspace.id) ? [...(workspaces ?? []), workspace] : workspaces
  const sharedRequest = launch.workspaceId
  const discoverWorkspaces = useCallback((discovered: WorkspaceIdentity[]) => {
    setRegistered(current => {
      const merged = new Map(current.map(item => [item.id, item]))
      for (const workspace of discovered) {
        const known = merged.get(workspace.id)
        merged.set(workspace.id, { ...known, ...workspace, repositories: workspace.repositories ?? known?.repositories })
      }
      return [...merged.values()]
    })
    const workspace = initialWorkspace(discovered, sharedRequest)
    if (workspace) adoptEntry(workspace)
  }, [adoptEntry, sharedRequest])
  const workspaceError = launchError ?? workspaceRead.error?.message
  const workspaceEntry: WorkspaceEntry | undefined = entry?.mode === "setup"
    ? { ...entry, mode: selection.opened ? "workspace" : "setup", workspace, workspaces: [...(available ?? [])] } : entry
  const viewContext: Omit<PageContext, "active" | "leavePage"> = {
    workspace, workspaceEntry, workspaces: available, workspaceError,
    requestedWorkspaceId: launch.workspaceId,
    catalogError: workspace ? undefined : launch.catalogError,
    retryWorkspace: needsWorkspaceEntry ? workspaceRead.reload : undefined,
    workspacePending: routes.active.id === "workspace" && !entry && !workspaceError,
    workspaceUnavailable: launch.selectionSource === "explicit" && !workspace,
    services: { bridge },
    addWorkspace,
    discoverWorkspaces,
    setWorkspaceDestination,
    selectWorkspace: selection.select,
    holdWorkspaceSelection: selection.hold,
    openWithoutLinking: selection.openWithoutLinking,
  }
  const linking = transition.phase === "linking"
  const switching = linking && transition.intent.kind !== "set-default"
  const blocked = linking || transition.phase === "confirming" || transition.phase === "guarding" || selection.holding
  const showWorkspaceLinks = viewPicker?.usesSharedWorkspace ?? true
  const control = <>
    {views.length > 1 && <select aria-label="Epic module" value={routes.active.id}
      className="h-8 shrink-0 rounded-md border bg-background px-2 text-sm text-foreground"
      onChange={event => {
        const view = views.find(item => item.id === event.target.value)
        if (view) routes.select(view.id)
      }}>
      {views.map(view => <option key={view.id} value={view.id}>{view.title}</option>)}
    </select>}
    {showWorkspaceLinks && selection.source === "project" && <span className="text-xs text-muted-foreground">Project default</span>}
    {showWorkspaceLinks && canLinkWorkspaces && selection.source === "thread" && context?.projectId && <Button variant="ghost" size="sm" disabled={blocked}
      onClick={selection.restoreDefault}>Use project default</Button>}
    {showWorkspaceLinks && canLinkWorkspaces && context?.projectId && workspace && <Button variant="ghost" size="sm" disabled={blocked}
      onClick={() => selection.setDefault(workspace)}>Set project default</Button>}
    {linking && <p role="status" className="text-xs">Linking workspace...</p>}
    {transition.phase === "idle" && transition.message && <p role="status" className="text-xs">{transition.message}</p>}
    {transition.phase === "failed" && <p role="alert" className="text-xs text-destructive">{transition.message}</p>}
    {displayControl}
  </>
  // Workspace setup has no pages to visit yet, and leaving it would drop the setup draft.
  const setup = routes.active.id === "workspace" && workspaceEntry?.mode === "setup"
  const navigation = setup ? [] : routes.active.features.flatMap(feature => !feature.enabled ? []
    : feature.pages.flatMap(({ nav }) => nav ? [{ ...nav, active: routes.pageHash === nav.href || routes.pageHash.startsWith(nav.href + "/") }] : []))
  const leaveViewPage = (view: ViewId, apply: () => void) => {
    const root = document.querySelector(`[data-epic-module="${CSS.escape(view)}"]`)
    const labels = root ? activeDrafts(root) : []
    if (labels.length) setLeaving({ view, apply, labels })
    else apply()
  }
  const leavePage = (href: string) => {
    if (href === routes.pageHash) {
      if (href === routes.active.home && reopenHome.current) leaveViewPage(routes.active.id, reopenHome.current)
      return
    }
    if (routeView(href) === routes.active.id) leaveViewPage(routes.active.id, () => navigateHash(href))
    else navigateHash(href)
  }
  const draftGuard = transition.phase === "guarding"
    ? { labels: transition.labels, action: "Switching workspaces", keep: selection.cancel, discard: selection.discard }
    : leaving && { labels: leaving.labels, action: "Leaving this page", keep: () => setLeaving(undefined), discard: () => {
      setLeaving(undefined)
      // A remount discards drafts that would outlive the navigation, so the choice holds in every view.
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
    <EpicChrome home={routes.active.home} navigation={navigation} controls={control}
      workspace={workspaceNavigation} onNavigate={leavePage}>
      {views.map(view => {
        const active = view.id === routes.active.id
        const hash = active ? routes.pageHash : routes.routes[view.id]
        if (hash === undefined) return null
        const resolution = resolvePage(view, hash)
        const context: PageContext = { ...viewContext, active, leavePage: apply => leaveViewPage(view.id, apply) }
        return <Activity key={view.id} mode={active ? "visible" : "hidden"}>
          <DraftInteractionLocked.Provider value={switching}>
            <div className="flex min-w-0 flex-1 flex-col" inert={switching} data-epic-module={view.id}
              data-workspace-id={workspace?.id}>
              <ModuleErrorBoundary key={workspaceRevision} name={view.title}>
                <FeatureScopes features={view.features} context={context} hash={hash} resolution={resolution}>
                  <RenderView key={discarded[view.id] ?? 0} view={view} resolution={resolution} context={context} />
                </FeatureScopes>
              </ModuleErrorBoundary>
            </div>
          </DraftInteractionLocked.Provider>
        </Activity>
      })}
    </EpicChrome>
    <Dialog open={draftGuard !== undefined} onOpenChange={open => { if (!open) draftGuard?.keep() }}>
      <DialogContent>
        <DialogHeader>
          <DialogTitle>Discard drafts?</DialogTitle>
          <DialogDescription>{draftGuard?.action} discards the open draft in {draftGuard?.labels.join(", ")}.</DialogDescription>
        </DialogHeader>
        <DialogFooter>
          <Button variant="outline" onClick={draftGuard?.keep}>Keep drafts</Button>
          <Button variant="destructive" onClick={draftGuard?.discard}>Discard drafts</Button>
        </DialogFooter>
      </DialogContent>
    </Dialog>
    <Dialog open={transition.phase === "confirming"} onOpenChange={open => { if (!open) selection.cancel() }}>
      <DialogContent>
        {transition.phase === "confirming" && <><DialogHeader>
          <DialogTitle>Link {transition.intent.workspace.name}?</DialogTitle>
          <DialogDescription>{transition.intent.scope === "project"
            ? "Use this workspace as the project default. Existing chat exceptions will keep their linked workspace."
            : linkContext?.projectId
              ? "Link this chat to the workspace. Also use it as the project default if the project has no default yet."
              : "Use this workspace by default when Epic opens in this chat."}</DialogDescription>
        </DialogHeader>
        {transition.message && <p role="alert" className="text-sm text-destructive">{transition.message}</p>}
        <DialogFooter className="flex-wrap">
          <Button variant="ghost" onClick={selection.cancel}>Cancel</Button>
          {transition.intent.kind === "open" && <Button variant="outline"
            onClick={selection.openConfirmedWithoutLinking}>Open without linking</Button>}
          <Button onClick={selection.confirm}>Link workspace</Button>
        </DialogFooter></>}
      </DialogContent>
    </Dialog>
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
    <p className="p-6">Page not found. <a className="underline" href={view.home} onClick={followPage(navigate, view.home)}>Go to {view.title} home</a></p>
  </Page>
  const { enabled, requires } = resolved.feature
  if (!enabled && requires) return <Page title={`Enable the ${requiredModules[requires]} module`}>
    <p className="p-6">Enable the {requiredModules[requires]} module to open this page.</p>
  </Page>
  if (!context.workspace && resolved.page.missingWorkspace) return resolved.page.missingWorkspace(context)
  if (!context.workspace && resolved.page.needsWorkspace) return <Page title={view.title}><div className="p-6"><WorkspaceUnavailable context={context} /></div></Page>
  return resolved.render(context)
}
