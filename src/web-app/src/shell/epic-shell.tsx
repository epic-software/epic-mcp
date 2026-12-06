import { Activity, useCallback, useEffect, useEffectEvent, useLayoutEffect, useMemo, useRef, useState, type ReactNode } from "react"
import type { EpicBridge, FeatureRequirement, PageContext, WorkspaceEntry, WorkspaceIdentity } from "@epic/web-ui/contracts"
import { navigateHash, routeView, type ViewId } from "@epic/web-ui/router"
import { useToolRead } from "@epic/web-ui/tool-read"
import { EpicChrome } from "@epic/web-ui/chrome/epic-chrome"
import { activeDrafts, DraftInteractionLocked, PageNavigation } from "@epic/web-ui/chrome/leave-guard"
import { WorkspaceNavigation } from "@epic/web-ui/components/app-breadcrumbs"
import { Page } from "@epic/web-ui/chrome/page"
import { Button } from "@epic/web-ui/components/button"
import { Dialog, DialogContent, DialogDescription, DialogFooter, DialogHeader, DialogTitle } from "@epic/web-ui/components/dialog"
import { ModuleErrorBoundary } from "@epic/web-ui/components/module-error-boundary"

import { workspaceToolClient } from "../lib/workspace-tool-client"
import { createWorkspaceLinkTools } from "./workspace-links"
import { launchParsers, type EpicLaunch } from "./launch"
import { enabledViews } from "./registry"
import { resolvePage, useEpicRoutes, type EpicView, type ViewFeature } from "./routes"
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
    setRegistered(current => current.some(item => item.id === workspace.id) ? current : [...current, workspace])
  }, [])
  const [indexWorkspaces, setIndexWorkspaces] = useState<WorkspaceIdentity[]>([])
  const [indexOverride, setIndexOverride] = useState<string>()
  const workspaces = registered.length ? [...(catalog ?? []), ...registered.filter(item => !catalog?.some(workspace => workspace.id === item.id))] : catalog
  const workspaceDestinations = useRef(new Map<string, string>())
  const setWorkspaceDestination = useCallback((hash: string, destination: string) => {
    workspaceDestinations.current.set(hash, destination)
  }, [])
  const linkContext = entry?.context ?? context
  const canLinkWorkspaces = entry?.canLinkWorkspaces ?? launch.canLinkWorkspaces
  const selection = useWorkspaceSelection({
    initial: {
      workspace: launch.workspaceEntry?.workspace ?? initialWorkspace(launch.workspaces, launch.workspaceId ?? launch.linkedWorkspaceId),
      source: launch.workspaceEntry?.selectionSource ?? (launch.workspaceId ? "explicit" : launch.linkedSource),
      opened: false, transition: { phase: "idle" },
    },
    context: canLinkWorkspaces ? linkContext : undefined,
    workspaces,
    gateway,
    guards: activeDrafts,
    onCommit: (changed, committed) => {
      if (changed || routes.active.id === "index") setIndexOverride(undefined)
      if (changed) {
        routes.changeWorkspace(workspaceDestinations.current)
        workspaceDestinations.current.clear()
      }
      if ((routes.active.id === "workspace" && entry?.mode === "setup") || (routes.active.id === "index" && indexOverride)) {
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
  const sharedRequest = launch.workspaceId ?? launch.linkedWorkspaceId
  const indexRequest = indexOverride ?? workspace?.id ?? sharedRequest
  const indexWorkspace = indexRequest ? indexWorkspaces.find(item => item.id === indexRequest)
    : available === undefined ? indexWorkspaces[0] : initialWorkspace(indexWorkspaces)
  const discoverWorkspaces = useCallback((discovered: WorkspaceIdentity[]) => {
    setRegistered(current => [...current.filter(item => !discovered.some(workspace => workspace.id === item.id)), ...discovered])
    const workspace = initialWorkspace(discovered, sharedRequest)
    if (workspace) adoptEntry(workspace)
  }, [adoptEntry, sharedRequest])
  const workspaceError = launchError ?? workspaceRead.error?.message
  const workspaceEntry: WorkspaceEntry | undefined = selection.opened && entry?.mode === "setup"
    ? { ...entry, mode: "workspace", workspace, workspaces: [...(available ?? [])] } : entry
  const viewContext: PageContext = {
    workspace, workspaceEntry, workspaces: available, workspaceError,
    retryWorkspace: needsWorkspaceEntry ? workspaceRead.reload : undefined,
    workspacePending: routes.active.id === "workspace" && !entry && !workspaceError,
    workspaceUnavailable: launch.workspaceId !== undefined && !workspace,
    reviewsAvailable: launch.reviewsAvailable,
    services: { bridge },
    addWorkspace,
    discoverWorkspaces,
    indexWorkspace,
    indexWorkspaceChosen: indexRequest !== undefined || indexWorkspaces.length === 1,
    indexWorkspaceUnavailable: indexRequest !== undefined && !indexWorkspace,
    setIndexWorkspaces,
    openIndexWorkspace: setIndexOverride,
    setWorkspaceDestination,
    selectWorkspace: selection.select,
    holdWorkspaceSelection: selection.hold,
    openWithoutLinking: selection.openWithoutLinking,
  }
  const linking = transition.phase === "linking"
  const switching = linking && transition.intent.kind !== "set-default"
  const blocked = linking || transition.phase === "confirming" || transition.phase === "guarding" || selection.holding
  const inIndex = routes.active.id === "index"
  const showWorkspaceLinks = !inIndex || (workspace !== undefined && workspace.id === indexWorkspace?.id)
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
  const leaveViewPage = (apply: () => void) => {
    const view = routes.active.id
    const root = document.querySelector(`[data-epic-module="${CSS.escape(view)}"]`)
    const labels = root ? activeDrafts(root) : []
    if (labels.length) setLeaving({ view, apply, labels })
    else apply()
  }
  const leavePage = (href: string) => {
    if (href === routes.pageHash) return
    if (routeView(href) === routes.active.id) leaveViewPage(() => navigateHash(href))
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
  const pickerWorkspaces = inIndex ? indexWorkspaces : available
  const pickerWorkspace = inIndex ? indexWorkspace : workspace
  const workspaceNavigation = pickerWorkspaces?.length ? {
    current: pickerWorkspace, workspaces: [...pickerWorkspaces], disabled: blocked, onSelect: (id: string) => {
      if (id === pickerWorkspace?.id) return
      const local = available?.find(item => item.id === id)
      if (local) void selection.select(local)
      else if (inIndex && indexWorkspaces.some(item => item.id === id)) leaveViewPage(() => {
        setIndexOverride(id)
        navigateHash(routes.active.home, true)
      })
    },
  } : undefined
  return <WorkspaceNavigation.Provider value={workspaceNavigation}><PageNavigation.Provider value={leavePage}>
    <EpicChrome home={routes.active.home} navigation={navigation} controls={control}
      workspace={workspaceNavigation} onNavigate={leavePage}>
      {views.map(view => {
        const active = view.id === routes.active.id
        const hash = active ? routes.pageHash : routes.routes[view.id]
        if (hash === undefined) return null
        const page = <FeatureScopes features={view.features} context={viewContext} hash={hash}>
          <RenderView view={view} hash={hash} context={viewContext} />
        </FeatureScopes>
        return <Activity key={view.id} mode={active ? "visible" : "hidden"}>
          <DraftInteractionLocked.Provider value={switching}>
            <div className="flex min-w-0 flex-1 flex-col" inert={switching} data-epic-module={view.id}
              data-workspace-id={view.id === "index" ? indexWorkspace?.id : workspace?.id}>
              <ModuleErrorBoundary key={`${view.id === "index" ? indexOverride ?? workspace?.id : workspace?.id}/${discarded[view.id] ?? 0}`} name={view.title}>
                {page}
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
}

/** Feature scopes wrap the whole view, so their state outlives a page change within it. */
function FeatureScopes({ features, context, hash, children }: {
  features: readonly ViewFeature[]; context: PageContext; hash: string; children: ReactNode
}) {
  const [feature, ...rest] = features
  if (!feature) return children
  const inner = <FeatureScopes features={rest} context={context} hash={hash}>{children}</FeatureScopes>
  const { Scope } = feature
  return Scope && feature.enabled ? <Scope context={context} hash={hash}>{inner}</Scope> : inner
}

const requiredModules: Record<FeatureRequirement, string> = { reviews: "Reviews" }

function RenderView({ view, hash, context }: { view: EpicView; hash: string; context: PageContext }) {
  const resolved = resolvePage(view, hash)
  if (!resolved) return <Page title="Page not found">
    <p className="p-6">Page not found. <a className="underline" href={view.home}>Go to {view.title} home</a></p>
  </Page>
  const { enabled, requires } = resolved.feature
  if (!enabled && requires) return <Page title={`Enable the ${requiredModules[requires]} module`}>
    <p className="p-6">Enable the {requiredModules[requires]} module to open this page.</p>
  </Page>
  if (resolved.page.needsWorkspace && !context.workspace) {
    const message = context.workspaceUnavailable ? "The requested workspace is unavailable."
      : context.workspaces === undefined || context.workspaces.length === 0 ? "No workspace is available to this Epic host."
      : "Select a workspace."
    return <Page title={view.title}><p role={context.workspaceUnavailable ? "alert" : "status"} className="p-6">{message}</p></Page>
  }
  return resolved.render(context)
}
