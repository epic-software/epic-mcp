import { Activity, useCallback, useMemo, useRef, type ReactNode } from "react"
import type { EpicBridge, PageContext, WorkspaceEntry } from "@epic/web-ui/contracts"
import type { ViewId } from "@epic/web-ui/router"
import { createToolClient } from "@epic/web-ui/tools"
import { useToolRead } from "@epic/web-ui/tool-read"
import { EpicChrome } from "@epic/web-ui/chrome/epic-chrome"
import { LeaveGuard } from "@epic/web-ui/chrome/leave-guard"
import { Page } from "@epic/web-ui/chrome/page"
import { Button } from "@epic/web-ui/components/button"
import { Dialog, DialogContent, DialogDescription, DialogFooter, DialogHeader, DialogTitle } from "@epic/web-ui/components/dialog"
import { ModuleErrorBoundary } from "@epic/web-ui/components/module-error-boundary"
import { PayloadMismatch } from "@epic/web-ui/payload"

import { createWorkspaceLinkTools } from "./workspace-links"
import { readWorkspaceEntry, type EpicLaunch } from "./launch"
import { enabledViews } from "./registry"
import { resolvePage, useEpicRoutes, type EpicView } from "./routes"
import { initialWorkspace, useWorkspaceSelection } from "./workspace-selection"

export function EpicShell({ launch, bridge, displayControl }: { launch: EpicLaunch; bridge: EpicBridge; displayControl?: ReactNode }) {
  const views = useMemo(() => enabledViews(launch.enabledModules), [launch.enabledModules])
  if (!launch.module || !views.length) return <p className="p-6" role="status">
    No Epic app modules are enabled. Set <code>MCP_MODULES</code> to enable <code>workspace</code>, <code>index</code>, <code>designer</code>, or a comma-separated combination, then restart Epic.
  </p>
  return <OpenedEpic launch={launch} bridge={bridge} initialView={launch.module} views={views} displayControl={displayControl} />
}

function OpenedEpic({ launch, bridge, initialView, views, displayControl }: {
  launch: EpicLaunch; bridge: EpicBridge; initialView: ViewId; views: EpicView[]; displayControl?: ReactNode
}) {
  const routes = useEpicRoutes(initialView, views, launch.reviewsAvailable)
  const client = useMemo(() => createToolClient(bridge), [bridge])
  const gateway = useMemo(() => createWorkspaceLinkTools(bridge), [bridge])
  const context = launch.workspaceEntry?.context ?? launch.workspaceContext
  const needsWorkspaceEntry = !launch.workspaceEntry && !launch.workspaceError
    && (routes.active.id === "workspace" || routes.routes.workspace !== undefined)
  const workspaceRead = useToolRead(needsWorkspaceEntry
    ? ["workspace_open", context] : null, signal => client.call("workspace_open", { ...(context && { context }) }, value => {
    const entry = readWorkspaceEntry(value)
    if (!entry) throw new PayloadMismatch("expected a Workspace entry")
    return entry
  }, { signal }))
  const entry = launch.workspaceEntry ?? workspaceRead.data
  const workspaces = entry?.workspaces ?? launch.workspaces
  const workspaceDestinations = useRef(new Map<string, string>())
  const setWorkspaceDestination = useCallback((hash: string, destination: string) => {
    workspaceDestinations.current.set(hash, destination)
  }, [])
  const guards = useRef(new Map<ViewId, string>())
  const setGuard = useCallback((view: ViewId, label?: string) => {
    if (label) guards.current.set(view, label)
    else guards.current.delete(view)
  }, [])
  const selection = useWorkspaceSelection({
    initial: {
      workspace: launch.workspaceEntry?.workspace ?? initialWorkspace(launch.workspaces, launch.workspaceId ?? launch.linkedWorkspaceId),
      source: launch.workspaceEntry?.selectionSource ?? (launch.workspaceId ? "explicit" : launch.linkedSource),
      opened: false, transition: { phase: "idle" },
    },
    context: entry?.context ?? context,
    workspaces,
    gateway,
    guards: () => [...guards.current.values()],
    onCommit: changed => {
      if (changed) {
        guards.current.clear()
        routes.changeWorkspace(workspaceDestinations.current)
        workspaceDestinations.current.clear()
      }
    },
  })
  const { transition } = selection
  const workspace = workspaces?.find(item => item.id === selection.workspace?.id) ?? selection.workspace
  const available = workspace && !workspaces?.some(item => item.id === workspace.id) ? [...(workspaces ?? []), workspace] : workspaces
  const workspaceError = launch.workspaceError ?? workspaceRead.error?.message
  const workspaceEntry: WorkspaceEntry | undefined = selection.opened && entry?.mode === "setup"
    ? { ...entry, mode: "workspace", workspace, workspaces: [...(available ?? [])] } : entry
  const viewContext: PageContext = {
    workspace, workspaceEntry, workspaces: available, workspaceError,
    workspacePending: routes.active.id === "workspace" && !entry && !workspaceError,
    workspaceUnavailable: launch.workspaceId !== undefined && !workspace,
    reviewsAvailable: launch.reviewsAvailable,
    services: { bridge },
    setWorkspaceDestination,
    selectWorkspace: selection.select, openWithoutLinking: selection.openWithoutLinking,
  }
  const linking = transition.phase === "linking"
  const blocked = linking || transition.phase === "confirming" || transition.phase === "guarding"
  const pickWorkspace = (id: string) => {
    const next = available?.find(item => item.id === id)
    if (next && next.id !== workspace?.id) void selection.select(next)
  }
  const control = <>
    {views.length > 1 && <select aria-label="Epic module" value={routes.active.id}
      className="h-8 shrink-0 rounded-md border bg-background px-2 text-sm text-foreground"
      onChange={event => {
        const view = views.find(item => item.id === event.target.value)
        if (view) routes.select(view.id)
      }}>
      {views.map(view => <option key={view.id} value={view.id}>{view.title}</option>)}
    </select>}
    {selection.source === "project" && <span className="text-xs text-muted-foreground">Project default</span>}
    {selection.source === "thread" && context?.projectId && <Button variant="ghost" size="sm" disabled={blocked}
      onClick={selection.restoreDefault}>Use project default</Button>}
    {context?.projectId && workspace && <Button variant="ghost" size="sm" disabled={blocked}
      onClick={() => selection.setDefault(workspace)}>Set project default</Button>}
    {linking && <p role="status" className="text-xs">Linking workspace...</p>}
    {transition.phase === "idle" && transition.message && <p role="status" className="text-xs">{transition.message}</p>}
    {transition.phase === "failed" && <p role="alert" className="text-xs text-destructive">{transition.message}</p>}
    {displayControl}
  </>
  const navigation = routes.active.features.flatMap(feature => feature.requires === "reviews" && !launch.reviewsAvailable ? []
    : feature.pages.flatMap(({ nav }) => nav ? [{ ...nav, active: routes.pageHash === nav.href || routes.pageHash.startsWith(nav.href + "/") }] : []))
  return <LeaveGuard.Provider value={setGuard}>
    <EpicChrome home={routes.active.home} navigation={navigation} controls={control}
      workspace={available?.length ? { current: workspace, workspaces: [...available], disabled: blocked, onSelect: pickWorkspace } : undefined}>
      {views.map(view => {
        const active = view.id === routes.active.id
        const hash = active ? routes.pageHash : routes.routes[view.id]
        if (hash === undefined) return null
        return <Activity key={view.id} mode={active ? "visible" : "hidden"}>
          <div className="flex min-w-0 flex-1 flex-col" data-epic-module={view.id} data-workspace-id={workspace?.id}>
            <ModuleErrorBoundary key={workspace?.id} name={view.title}>
              <RenderView view={view} hash={hash} context={viewContext} />
            </ModuleErrorBoundary>
          </div>
        </Activity>
      })}
    </EpicChrome>
    <Dialog open={transition.phase === "guarding"} onOpenChange={open => { if (!open) selection.cancel() }}>
      <DialogContent>
        <DialogHeader>
          <DialogTitle>Discard drafts?</DialogTitle>
          <DialogDescription>Switching workspaces discards the open draft in {transition.phase === "guarding" && transition.labels.join(", ")}.</DialogDescription>
        </DialogHeader>
        <DialogFooter>
          <Button variant="outline" onClick={selection.cancel}>Keep drafts</Button>
          <Button variant="destructive" onClick={selection.discard}>Discard drafts</Button>
        </DialogFooter>
      </DialogContent>
    </Dialog>
    <Dialog open={transition.phase === "confirming"} onOpenChange={open => { if (!open) selection.cancel() }}>
      <DialogContent>
        {transition.phase === "confirming" && <><DialogHeader>
          <DialogTitle>Link {transition.intent.workspace.name}?</DialogTitle>
          <DialogDescription>{transition.intent.scope === "project"
            ? "Use this workspace as the project default."
            : "Use this workspace by default when Epic opens in this chat."}</DialogDescription>
        </DialogHeader>
        {transition.message && <p role="alert" className="text-sm text-destructive">{transition.message}</p>}
        <DialogFooter className="flex-wrap">
          <Button variant="ghost" onClick={selection.cancel}>Cancel</Button>
          {transition.intent.kind === "open" && <Button variant="outline"
            onClick={() => selection.openWithoutLinking(transition.intent.workspace)}>Open without linking</Button>}
          <Button onClick={selection.confirm}>Link workspace</Button>
        </DialogFooter></>}
      </DialogContent>
    </Dialog>
  </LeaveGuard.Provider>
}

function RenderView({ view, hash, context }: { view: EpicView; hash: string; context: PageContext }) {
  const resolved = resolvePage(view, hash, context.reviewsAvailable)
  if (!resolved) return <Page title="Page not found">
    <p className="p-6">Page not found. <a className="underline" href={view.home}>Go to {view.title} home</a></p>
  </Page>
  if (!resolved.enabled) return <Page title="Enable the Reviews module"><p className="p-6">Enable the Reviews module to open this page.</p></Page>
  if (resolved.page.needsWorkspace && !context.workspace) {
    const message = context.workspaceUnavailable ? "The requested workspace is unavailable."
      : context.workspaces === undefined || context.workspaces.length === 0 ? "No workspace is available to this Epic host."
      : "Select a workspace."
    return <Page title={view.title}><p role={context.workspaceUnavailable ? "alert" : "status"} className="p-6">{message}</p></Page>
  }
  return resolved.render(context)
}
