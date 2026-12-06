import { Activity, StrictMode, useEffect, useEffectEvent, useMemo, useRef, useState, type ReactNode } from "react"
import { createRoot } from "react-dom/client"
import { useApp } from "@modelcontextprotocol/ext-apps/react"
import { applyHostStyleVariables } from "@modelcontextprotocol/ext-apps"
import type { App as McpApp, McpUiHostContext } from "@modelcontextprotocol/ext-apps"

import { ConnectedIndex } from "@epic/index-ui/connected-index"
import { App, type WorkspaceDetailNavigation } from "@/App"
import { collectionHref, parseReviewRoute } from "@/lib/finding-navigation"
import { parsePullRequestRoute } from "@/viewmodels/pull-request-detail"
import { DesignerView } from "@/designer/designer-view"
import { ThemeProvider } from "@epic/web-ui/components/theme-provider"
import { initializeTheme } from "@epic/web-ui/theme"
import { Button } from "@/components/ui/button"
import { Dialog, DialogContent, DialogDescription, DialogFooter, DialogHeader, DialogTitle } from "@/components/ui/dialog"
import { ModuleErrorBoundary } from "@epic/web-ui/components/module-error-boundary"
import { WorkspaceSetup } from "@/components/workspace-setup"
import { createMcpWorkspaceGateway, type WorkspaceEntry, type WorkspaceContext, type WorkspaceContextSelection } from "@/lib/mcp-workspace-gateway"
import type { WorkspaceIdentity } from "@/lib/workspace-gateway"
import { createDiagramRendererLoader, WorkspaceDiagramRenderer } from "@/lib/workspace-diagram-renderer"
import "@/index.css"
import { loadEpicBrandFont } from "@epic/web-ui/brand-font"

// Register the bundled bytes because the app sandbox can reject font URL loads.
loadEpicBrandFont()

initializeTheme()

type WorkspaceLink = {
  workspace: WorkspaceIdentity
  scope: "thread" | "project"
  openWorkspace: boolean
  navigation?: WorkspaceDetailNavigation
}

function ConnectedWorkspace({ app, entry, moduleControl, onOpenWorkspace }: {
  app: McpApp
  entry: WorkspaceEntry
  moduleControl?: ReactNode
  onOpenWorkspace: (workspace?: WorkspaceIdentity, selection?: WorkspaceContextSelection) => void
}) {
  const workspaceId = entry?.workspace?.id
  const gateway = useMemo(() => createMcpWorkspaceGateway(app, workspaceId, entry?.reviewsAvailable), [app, workspaceId, entry?.reviewsAvailable])
  const loadDiagramRenderer = useMemo(() => createDiagramRendererLoader(app), [app])
  const [host, setHost] = useState(() => app.getHostContext())
  const [displayError, setDisplayError] = useState("")
  const [linkMessage, setLinkMessage] = useState("")
  const [pendingLink, setPendingLink] = useState<WorkspaceLink>()
  const [linking, setLinking] = useState(false)
  const changingWorkspace = useRef(false)
  const initialLink = useRef("")
  function commitWorkspace(workspace?: WorkspaceIdentity, selection?: WorkspaceContextSelection, navigation?: WorkspaceDetailNavigation) {
    if (workspace?.id !== workspaceId) {
      const currentHash = window.location.hash
      const currentPage = currentHash.slice(1)
      const review = parseReviewRoute(currentPage)
      if (navigation?.from === currentHash) window.location.hash = navigation.to
      else if (parsePullRequestRoute(currentPage)) window.location.hash = "#repositories"
      else if (review?.record) window.location.hash = collectionHref(review.collection)
    }
    onOpenWorkspace(workspace, selection)
  }

  async function linkWorkspace(attempt: WorkspaceLink, confirmed = false) {
    const { workspace, scope, openWorkspace, navigation } = attempt
    if (!entry?.context) return
    if (changingWorkspace.current) return
    changingWorkspace.current = true
    setLinking(true)
    setLinkMessage("Linking workspace...")
    try {
      const selection = await gateway.linkWorkspaceContext(workspace.id, entry.context, scope, undefined, confirmed)
      if (selection.requiresConfirmation) {
        setPendingLink(attempt)
        setLinkMessage("")
      } else {
        if (openWorkspace && selection.workspaceId !== workspace.id)
          throw new Error("Epic confirmed a different workspace. The current workspace is still open.")
        setPendingLink(undefined)
        if (openWorkspace) commitWorkspace(workspace, selection, navigation)
        setLinkMessage(openWorkspace ? "" : "Project default updated.")
      }
    } catch (error) {
      setLinkMessage(error instanceof Error ? error.message : "Could not link the workspace.")
    } finally { changingWorkspace.current = false; setLinking(false) }
  }
  async function openWorkspace(workspace?: WorkspaceIdentity, navigation?: WorkspaceDetailNavigation) {
    if (changingWorkspace.current || pendingLink) return
    if (!workspace || !entry?.context) { commitWorkspace(workspace, undefined, navigation); return }
    await linkWorkspace({ workspace, scope: entry.context.threadId ? "thread" : "project", openWorkspace: true, navigation })
  }
  const linkInitialWorkspace = useEffectEvent(linkWorkspace)
  useEffect(() => {
    if (entry?.mode !== "workspace" || !entry.workspace || !entry.context || entry.selectionSource) return
    const key = JSON.stringify([entry.workspace.id, entry.context])
    if (initialLink.current === key) return
    initialLink.current = key
    void linkInitialWorkspace({ workspace: entry.workspace, scope: entry.context.threadId ? "thread" : "project", openWorkspace: true })
  }, [entry])
  useEffect(() => {
    const update = (change: McpUiHostContext) => setHost((current) => ({ ...current, ...change }))
    app.addEventListener("hostcontextchanged", update)
    return () => app.removeEventListener("hostcontextchanged", update)
  }, [app])

  useEffect(() => {
    if (host?.styles?.variables) applyHostStyleVariables(host.styles.variables)
  }, [host?.styles?.variables])

  const requestedFullscreen = useRef(false)
  useEffect(() => {
    if (requestedFullscreen.current) return
    if (host?.displayMode === "fullscreen") {
      requestedFullscreen.current = true
      return
    }
    if (host?.displayMode !== "inline" || !host.availableDisplayModes?.includes("fullscreen")) return

    requestedFullscreen.current = true
    void app.requestDisplayMode({ mode: "fullscreen" }).then(({ mode }) => {
      setHost((current) => ({ ...current, displayMode: mode }))
    }, () => {
      // The manual control remains available if the host requires a click.
    })
  }, [app, host])

  const nextMode = host?.displayMode === "fullscreen" ? "inline" : "fullscreen"
  const renderControl = (navigation?: WorkspaceDetailNavigation) => <>
    {moduleControl}
    {entry.selectionSource === "project" && <span className="text-xs text-muted-foreground">Project default</span>}
    {entry?.selectionSource === "thread" && entry.context?.projectId && <Button variant="ghost" size="sm" onClick={async () => {
      if (changingWorkspace.current || !entry.context) return
      changingWorkspace.current = true
      try {
        const selection = await gateway.unlinkWorkspaceContext(entry.context, "thread")
        commitWorkspace(entry.workspaces.find(workspace => workspace.id === selection.workspaceId), selection, navigation)
        setLinkMessage("")
      } catch (error) { setLinkMessage(error instanceof Error ? error.message : "Could not restore the project default.") }
      finally { changingWorkspace.current = false }
    }}>Use project default</Button>}
    {entry?.context?.projectId && entry.workspace && <Button variant="ghost" size="sm" disabled={linking || !!pendingLink} onClick={() => {
      if (entry.workspace) void linkWorkspace({ workspace: entry.workspace, scope: "project", openWorkspace: false })
    }}>Set project default</Button>}
    {linkMessage && <span role="status" className="text-xs">{linkMessage}</span>}
    {host?.availableDisplayModes?.includes(nextMode) && <Button variant="ghost" size="sm" onClick={async () => {
      setDisplayError("")
      try {
        const result = await app.requestDisplayMode({ mode: nextMode })
        setHost((current) => ({ ...current, displayMode: result.mode }))
      } catch {
        setDisplayError("The host could not change the display mode.")
      }
    }}>{nextMode === "fullscreen" ? "Fullscreen" : "Exit fullscreen"}</Button>}
    {displayError && <span role="status" className="text-xs">{displayError}</span>}
  </>
  return <ThemeProvider hostTheme={host?.theme}>
    {entry.mode === "setup" ? <WorkspaceSetup key={entry.draftId} entry={entry} gateway={gateway} displayControl={renderControl()} onOpenWorkspace={openWorkspace} onOpenWithoutLinking={workspace => { commitWorkspace(workspace); setLinkMessage("") }} />
      : !entry.workspace && entry.workspaces.length === 0 ? <div className="space-y-4 p-6">
        {renderControl()}
        <p role="status">No workspace is available to this Epic host.</p>
      </div>
      : <WorkspaceDiagramRenderer.Provider value={loadDiagramRenderer}>
        <App key={workspaceId} gateway={gateway} workspace={entry.workspace} workspaces={entry.workspaces}
          onSelectWorkspace={openWorkspace} reviewsAvailable={entry.reviewsAvailable} renderDisplayControl={renderControl} />
      </WorkspaceDiagramRenderer.Provider>}
    <Dialog open={!!pendingLink} onOpenChange={open => { if (!open && !linking) { setPendingLink(undefined); setLinkMessage("") } }}>
      <DialogContent showCloseButton={!linking} onEscapeKeyDown={event => { if (linking) event.preventDefault() }} onInteractOutside={event => { if (linking) event.preventDefault() }}>
        <DialogHeader><DialogTitle>Link {pendingLink?.workspace.name}?</DialogTitle>
          <DialogDescription>{pendingLink?.scope === "project"
            ? "Use this workspace as the project default. Existing chat exceptions will keep their linked workspace."
            : entry?.context?.projectId
              ? "Link this chat to the workspace. Also use it as the project default if the project has no default yet."
              : "Use this workspace by default when Epic opens in this chat."}</DialogDescription>
        </DialogHeader>
        {linkMessage && <p role="alert" className="text-sm text-destructive">{linkMessage}</p>}
        <DialogFooter className="flex-wrap">
          <Button variant="ghost" disabled={linking} onClick={() => { setPendingLink(undefined); setLinkMessage("") }}>Cancel</Button>
          {pendingLink?.openWorkspace && <Button variant="outline" disabled={linking} onClick={() => {
            commitWorkspace(pendingLink.workspace, undefined, pendingLink.navigation)
            setPendingLink(undefined); setLinkMessage("")
          }}>Open without linking</Button>}
          <Button disabled={linking || !pendingLink} onClick={() => {
            if (pendingLink) void linkWorkspace(pendingLink, true)
          }}>{linking ? "Linking..." : "Link workspace"}</Button>
        </DialogFooter>
      </DialogContent>
    </Dialog>
  </ThemeProvider>
}

function workspaceIdentity(value: unknown): WorkspaceIdentity | undefined {
  if (!value || typeof value !== "object") return undefined
  const { id, code, name, repositories } = value as Partial<WorkspaceIdentity>
  if (typeof id === "string" && typeof code === "string" && typeof name === "string") {
    return { id, code, name, repositories: Array.isArray(repositories)
      ? repositories.filter(repository => repository && typeof repository.id === "string" && typeof repository.name === "string")
      : [] }
  }
}

function workspaceContext(value: unknown): WorkspaceContext | undefined {
  if (!value || typeof value !== "object") return undefined
  const { authority, threadId, projectId } = value as Partial<WorkspaceContext>
  if (typeof authority !== "string" || !authority.trim()) return undefined
  if (threadId != null && (typeof threadId !== "string" || !threadId.trim())) return undefined
  if (projectId != null && (typeof projectId !== "string" || !projectId.trim())) return undefined
  if (!threadId && !projectId) return undefined
  return { authority, threadId, projectId }
}

const moduleLabels = { workspace: "Workspace", index: "Index", designer: "Designer" } as const

type EpicModule = keyof typeof moduleLabels

interface EpicEntry {
  enabledModules: EpicModule[]
  module: EpicModule | null
  workspaceEntry?: WorkspaceEntry
  workspaceError?: string
  workspaceContext?: WorkspaceContext
  workspaceId?: string
  linkedWorkspaceId?: string
}

function asRecord(value: unknown): Record<string, unknown> | undefined {
  if (value && typeof value === "object") return value as Record<string, unknown>
}

function readWorkspaceEntry(value: unknown): WorkspaceEntry | undefined {
  const data = asRecord(value)
  const workspaces = Array.isArray(data?.workspaces)
    ? data.workspaces.map(workspaceIdentity).filter((item): item is WorkspaceIdentity => Boolean(item))
    : []
  const initial = workspaceIdentity(data?.workspace)
  const workspace = workspaces.find(item => item.id === initial?.id)
  const reviewsAvailable = data?.reviewsAvailable === true
  const context = workspaceContext(data?.context)
  const selectionSource: WorkspaceEntry["selectionSource"] = data?.selectionSource === "thread" || data?.selectionSource === "project" || data?.selectionSource === "explicit" ? data.selectionSource : null
  const entry = { workspace, workspaces, reviewsAvailable, context, selectionSource }
  if (data?.mode === "setup" && typeof data.firstWorkspace === "boolean" && typeof data.draftId === "string") {
    return { ...entry, mode: "setup", firstWorkspace: data.firstWorkspace, draftId: data.draftId }
  }
  if (data?.mode === "workspace") return { ...entry, mode: "workspace" }
}

function isEpicModule(value: unknown): value is EpicModule {
  return typeof value === "string" && Object.hasOwn(moduleLabels, value)
}

function readEpicEntry(value: unknown): EpicEntry | undefined {
  const data = asRecord(value)
  if (!Array.isArray(data?.enabledModules)) {
    const workspaceEntry = readWorkspaceEntry(data)
    if (workspaceEntry) return { enabledModules: ["workspace"], module: "workspace", workspaceEntry }
    return
  }

  const enabledModules = data.enabledModules.filter(isEpicModule)
  if (enabledModules.length === 0) return { enabledModules, module: null }
  if (!isEpicModule(data.module) || !enabledModules.includes(data.module)) return
  return {
    enabledModules, module: data.module,
    workspaceEntry: readWorkspaceEntry(data.workspaceEntry),
    workspaceError: typeof data.workspaceError === "string" ? data.workspaceError : undefined,
    workspaceContext: workspaceContext(data.workspaceContext),
    workspaceId: typeof data.workspaceId === "string" ? data.workspaceId : undefined,
    linkedWorkspaceId: typeof data.linkedWorkspaceId === "string" ? data.linkedWorkspaceId
      : typeof data.indexWorkspaceId === "string" ? data.indexWorkspaceId : undefined,
  }
}

type LaunchResult = Awaited<ReturnType<McpApp["callServerTool"]>>

function toolError(result: LaunchResult) {
  return result.content.find(block => block.type === "text")?.text || "Epic could not open the requested view."
}

function ConnectedEpic({ app, launch }: { app: McpApp; launch: EpicEntry }) {
  const [module, setModule] = useState(launch.module)
  const [entry, setEntry] = useState(launch.workspaceEntry)
  const [opened, setOpened] = useState<EpicModule[]>(launch.module ? [launch.module] : [])
  const launchWorkspaceId = launch.workspaceId ?? launch.linkedWorkspaceId
  const [indexScope, setIndexScope] = useState(() => launchWorkspaceId ? { id: launchWorkspaceId } : undefined)
  const designerWorkspaceId = entry ? entry.workspace?.id : launchWorkspaceId
  const [error, setError] = useState(launch.workspaceError ?? "")

  useEffect(() => {
    if (module !== "workspace" || entry || error) return
    const abort = new AbortController()
    const args = {
      ...(launch.workspaceContext && { context: launch.workspaceContext }),
      ...(launch.workspaceId && { workspaceId: launch.workspaceId }),
    }
    void app.callServerTool({ name: "workspace_open", arguments: args }, { signal: abort.signal }).then(result => {
      if (abort.signal.aborted) return
      if (result.isError) throw new Error(toolError(result))
      const workspace = readWorkspaceEntry(result.structuredContent)
      if (!workspace) throw new Error("Epic did not return a workspace entry.")
      setEntry(workspace)
    }).catch((failure: unknown) => {
      if (!abort.signal.aborted) setError(failure instanceof Error ? failure.message : "Epic could not open Workspace.")
    })
    return () => abort.abort()
  }, [app, entry, error, launch, module])

  if (!module) return <p className="p-6" role="status">
    No Epic app modules are enabled. Set <code>MCP_MODULES</code> to enable <code>workspace</code>, <code>index</code>, <code>designer</code>, or a comma-separated combination, then restart Epic.
  </p>
  const control = launch.enabledModules.length > 1 && <select
    aria-label="Epic module"
    className="h-8 shrink-0 rounded-md border bg-background px-2 text-sm text-foreground"
    value={module}
    onChange={event => {
      const next = event.target.value
      if (!isEpicModule(next)) return
      setOpened(current => current.includes(next) ? current : [...current, next])
      if (next === "index" && entry?.workspace) setIndexScope({ id: entry.workspace.id })
      setError("")
      setModule(next)
    }}>
    {launch.enabledModules.map(id => <option key={id} value={id}>{moduleLabels[id]}</option>)}
  </select>

  return <>
    {/* Suspend the inactive module without losing its in-progress forms. */}
    {opened.includes("index") && <Activity mode={module === "index" ? "visible" : "hidden"}>
      <ModuleErrorBoundary name="Index" control={control}>
        <ConnectedIndex app={app} workspaceScope={indexScope} moduleControl={control || undefined} />
      </ModuleErrorBoundary>
    </Activity>}
    {opened.includes("designer") && <Activity mode={module === "designer" ? "visible" : "hidden"}>
      <ModuleErrorBoundary key={designerWorkspaceId} name="Designer" control={control}>
        <DesignerView app={app} workspaceId={designerWorkspaceId} moduleControl={control || undefined} />
      </ModuleErrorBoundary>
    </Activity>}
    {entry ? <Activity mode={module === "workspace" ? "visible" : "hidden"}>
      <ModuleErrorBoundary name="Workspace" control={control}>
        <ConnectedWorkspace app={app} entry={entry} moduleControl={control} onOpenWorkspace={(workspace, selection) => setEntry(current =>
          current && {
            mode: "workspace",
            workspace,
            workspaces: workspace && !current.workspaces.some(item => item.id === workspace.id) ? [...current.workspaces, workspace] : current.workspaces,
            context: selection?.context ?? current.context,
            selectionSource: selection ? selection.source : "explicit",
            reviewsAvailable: current.reviewsAvailable,
          })} />
      </ModuleErrorBoundary>
    </Activity> : module === "workspace" && <div className="flex items-center gap-4 p-6">
      {control}
      {error ? <p role="alert">{error}</p> : <p role="status">Opening Epic workspace...</p>}
    </div>}
  </>
}

function EpicView() {
  const [launch, setLaunch] = useState<{ entry: EpicEntry; revision: number }>()
  const [launchError, setLaunchError] = useState("")
  const { app, isConnected, error } = useApp({
    appInfo: { name: "epic", title: "Epic", version: "1.0.0" },
    capabilities: { availableDisplayModes: ["inline", "fullscreen"] },
    strict: true,
    onAppCreated(app) {
      app.addEventListener("toolresult", (result) => {
        const entry = !result.isError && readEpicEntry(result.structuredContent)
        if (!entry) {
          setLaunchError(result.isError ? toolError(result) : "Epic did not return an app entry.")
          return
        }
        setLaunch(current => ({ entry, revision: (current?.revision ?? 0) + 1 }))
        setLaunchError("")
      })
    },
  })

  if (error) return <p className="p-6" role="alert">Could not connect to Epic: {error.message}</p>
  if (launchError) return <p className="p-6" role="alert">{launchError}</p>
  if (!isConnected || !app || !launch) return <p className="p-6" role="status">Opening Epic...</p>
  return <ConnectedEpic key={launch.revision} app={app} launch={launch.entry} />
}

createRoot(document.getElementById("root")!).render(
  <StrictMode>
    {window.parent === window
      ? <p className="p-6">Open Epic from an MCP Apps host using epic_open.</p>
      : <EpicView />}
  </StrictMode>,
)
