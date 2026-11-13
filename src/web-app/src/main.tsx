import { StrictMode, useEffect, useMemo, useRef, useState } from "react"
import { createRoot } from "react-dom/client"
import { useApp } from "@modelcontextprotocol/ext-apps/react"
import { applyHostStyleVariables } from "@modelcontextprotocol/ext-apps"
import type { App as McpApp, McpUiHostContext } from "@modelcontextprotocol/ext-apps"

import { App } from "@/App"
import { ThemeProvider } from "@epic/web-ui/components/theme-provider"
import { initializeTheme } from "@epic/web-ui/theme"
import { Button } from "@/components/ui/button"
import { Dialog, DialogContent, DialogDescription, DialogFooter, DialogHeader, DialogTitle } from "@/components/ui/dialog"
import { WorkspaceSetup } from "@/components/workspace-setup"
import { createMcpWorkspaceGateway, type WorkspaceEntry, type WorkspaceContext, type WorkspaceContextSelection } from "@/lib/mcp-workspace-gateway"
import type { WorkspaceIdentity } from "@/lib/workspace-gateway"
import { createDiagramRendererLoader, WorkspaceDiagramRenderer } from "@/lib/workspace-diagram-renderer"
import "@/index.css"
import { loadEpicBrandFont } from "@epic/web-ui/brand-font"

// Register the bundled bytes because the app sandbox can reject font URL loads.
loadEpicBrandFont()

initializeTheme()

function ConnectedWorkspace({ app, entry, onOpenWorkspace }: { app: McpApp; entry: WorkspaceEntry | null; onOpenWorkspace: (workspace?: WorkspaceIdentity, selection?: WorkspaceContextSelection) => void }) {
  const workspaceId = entry?.workspace?.id
  const gateway = useMemo(() => createMcpWorkspaceGateway(app, workspaceId, entry?.reviewsAvailable, entry?.domainDrivenDesignAvailable), [app, workspaceId, entry?.reviewsAvailable, entry?.domainDrivenDesignAvailable])
  const loadDiagramRenderer = useMemo(() => createDiagramRendererLoader(app), [app])
  const [host, setHost] = useState(() => app.getHostContext())
  const [displayError, setDisplayError] = useState("")
  const [linkMessage, setLinkMessage] = useState("")
  const [pendingLink, setPendingLink] = useState<{ workspace: WorkspaceIdentity; scope: "thread" | "project"; openWorkspace: boolean }>()
  const [linking, setLinking] = useState(false)
  const changingWorkspace = useRef(false)
  const initialLink = useRef("")
  async function linkWorkspace(workspace: WorkspaceIdentity, scope: "thread" | "project", openWorkspace: boolean, confirmed = false) {
    if (!entry?.context) return
    if (changingWorkspace.current) return
    changingWorkspace.current = true
    setLinking(true)
    setLinkMessage("Linking workspace...")
    try {
      const selection = await gateway.linkWorkspaceContext(workspace.id, entry.context, scope, undefined, confirmed)
      if (selection.requiresConfirmation) {
        setPendingLink({ workspace, scope, openWorkspace })
        setLinkMessage("")
      } else {
        setPendingLink(undefined)
        if (openWorkspace) onOpenWorkspace(workspace, selection)
        setLinkMessage(openWorkspace ? "" : "Project default updated.")
      }
    } catch (error) {
      setLinkMessage(error instanceof Error ? error.message : "Could not link the workspace.")
    } finally { changingWorkspace.current = false; setLinking(false) }
  }
  async function openWorkspace(workspace?: WorkspaceIdentity) {
    if (changingWorkspace.current || pendingLink) return
    if (!workspace || !entry?.context) { onOpenWorkspace(workspace); return }
    await linkWorkspace(workspace, entry.context.threadId ? "thread" : "project", true)
  }
  useEffect(() => {
    if (entry?.mode !== "workspace" || !entry.workspace || !entry.context || entry.selectionSource) return
    const key = JSON.stringify([entry.workspace.id, entry.context])
    if (initialLink.current === key) return
    initialLink.current = key
    void linkWorkspace(entry.workspace, entry.context.threadId ? "thread" : "project", true)
  }, [entry, gateway])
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
  const control = <>
    {entry?.selectionSource === "project" && <span className="text-xs text-muted-foreground">Project default</span>}
    {entry?.selectionSource === "thread" && entry.context?.projectId && <Button variant="ghost" size="sm" onClick={async () => {
      if (changingWorkspace.current || !entry.context) return
      changingWorkspace.current = true
      try {
        const selection = await gateway.unlinkWorkspaceContext(entry.context, "thread")
        onOpenWorkspace(entry.workspaces.find(workspace => workspace.id === selection.workspaceId), selection)
        setLinkMessage("")
      } catch (error) { setLinkMessage(error instanceof Error ? error.message : "Could not restore the project default.") }
      finally { changingWorkspace.current = false }
    }}>Use project default</Button>}
    {entry?.context?.projectId && entry.workspace && <Button variant="ghost" size="sm" disabled={linking || !!pendingLink} onClick={() => {
      if (entry.workspace) void linkWorkspace(entry.workspace, "project", false)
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
    {!entry ? <p className="p-6" role="status">Opening Epic workspace...</p>
      : entry.mode === "setup" ? <WorkspaceSetup key={entry.draftId} entry={entry} gateway={gateway} displayControl={control} onOpenWorkspace={openWorkspace} />
      : <WorkspaceDiagramRenderer.Provider value={loadDiagramRenderer}>
        <App key={workspaceId} gateway={gateway} workspace={entry.workspace} workspaces={entry.workspaces}
          onSelectWorkspace={openWorkspace} reviewsAvailable={entry.reviewsAvailable} domainDrivenDesignAvailable={entry.domainDrivenDesignAvailable} displayControl={control} />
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
            onOpenWorkspace(pendingLink.workspace)
            setPendingLink(undefined); setLinkMessage("")
          }}>Open without linking</Button>}
          <Button disabled={linking || !pendingLink} onClick={() => {
            if (pendingLink) void linkWorkspace(pendingLink.workspace, pendingLink.scope, pendingLink.openWorkspace, true)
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

function WorkspaceView() {
  const [entry, setEntry] = useState<WorkspaceEntry | null>(null)
  const [launchError, setLaunchError] = useState("")
  const { app, isConnected, error } = useApp({
    appInfo: { name: "epic-workspace", title: "Epic workspace", version: "1.0.0" },
    capabilities: { availableDisplayModes: ["inline", "fullscreen"] },
    strict: true,
    onAppCreated(app) {
      app.addEventListener("toolresult", (result) => {
        if (result.isError) {
          const message = result.content.find((block) => block.type === "text")
          setLaunchError(message?.text || "Epic could not open the workspace.")
          return
        }
        const data = result.structuredContent as Record<string, unknown> | undefined
        const workspaces = Array.isArray(data?.workspaces)
          ? data.workspaces.map(workspaceIdentity).filter((item): item is WorkspaceIdentity => Boolean(item))
          : []
        const initial = workspaceIdentity(data?.workspace)
        const workspace = workspaces.find(item => item.id === initial?.id)
        const reviewsAvailable = data?.reviewsAvailable === true
        const domainDrivenDesignAvailable = data?.domainDrivenDesignAvailable === true
        const context = workspaceContext(data?.context)
        const selectionSource = data?.selectionSource === "thread" || data?.selectionSource === "project" || data?.selectionSource === "explicit" ? data.selectionSource : null
        if (data?.mode === "setup" && typeof data.firstWorkspace === "boolean" && typeof data.draftId === "string") {
          setEntry({ mode: "setup", firstWorkspace: data.firstWorkspace, draftId: data.draftId, workspace, workspaces, reviewsAvailable, domainDrivenDesignAvailable, context, selectionSource })
        } else if (data?.mode === "workspace") {
          setEntry({ mode: "workspace", workspace, workspaces, reviewsAvailable, domainDrivenDesignAvailable, context, selectionSource })
        } else {
          setLaunchError("Epic did not return a workspace entry.")
          return
        }
        setLaunchError("")
      })
    },
  })

  if (error) return <p className="p-6" role="alert">Could not connect to Epic workspace: {error.message}</p>
  if (launchError) return <p className="p-6" role="alert">{launchError}</p>
  if (!isConnected || !app) return <p className="p-6" role="status">Connecting to Epic workspace...</p>
  return <ConnectedWorkspace app={app} entry={entry} onOpenWorkspace={(workspace, selection) => setEntry(current =>
    current && {
      mode: "workspace",
      workspace,
      workspaces: workspace && !current.workspaces.some(item => item.id === workspace.id) ? [...current.workspaces, workspace] : current.workspaces,
      context: selection?.context ?? current.context,
      selectionSource: selection ? selection.source : "explicit",
      reviewsAvailable: current.reviewsAvailable,
      domainDrivenDesignAvailable: current.domainDrivenDesignAvailable,
    })} />
}

createRoot(document.getElementById("root")!).render(
  <StrictMode>
    {window.parent === window
      ? <p className="p-6">Open Epic workspace from an MCP Apps host using workspace_open or create_workspace.</p>
      : <WorkspaceView />}
  </StrictMode>,
)
