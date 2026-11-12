import { StrictMode, useEffect, useMemo, useRef, useState } from "react"
import { createRoot } from "react-dom/client"
import { useApp } from "@modelcontextprotocol/ext-apps/react"
import { applyHostStyleVariables } from "@modelcontextprotocol/ext-apps"
import type { App as McpApp, McpUiHostContext } from "@modelcontextprotocol/ext-apps"

import { App } from "@/App"
import { ThemeProvider } from "@epic/web-ui/components/theme-provider"
import { initializeTheme } from "@epic/web-ui/theme"
import { Button } from "@/components/ui/button"
import { WorkspaceSetup } from "@/components/workspace-setup"
import { createMcpWorkspaceGateway, type WorkspaceEntry } from "@/lib/mcp-workspace-gateway"
import type { WorkspaceIdentity } from "@/lib/workspace-gateway"
import { createDiagramRendererLoader, WorkspaceDiagramRenderer } from "@/lib/workspace-diagram-renderer"
import "@/index.css"
import { loadEpicBrandFont } from "@epic/web-ui/brand-font"

// Register the bundled bytes because the app sandbox can reject font URL loads.
loadEpicBrandFont()

initializeTheme()

function ConnectedWorkspace({ app, entry, onOpenWorkspace }: { app: McpApp; entry: WorkspaceEntry | null; onOpenWorkspace: (workspace?: WorkspaceIdentity) => void }) {
  const workspaceId = entry?.workspace?.id
  const gateway = useMemo(() => createMcpWorkspaceGateway(app, workspaceId, entry?.reviewsAvailable, entry?.domainDrivenDesignAvailable), [app, workspaceId, entry?.reviewsAvailable, entry?.domainDrivenDesignAvailable])
  const loadDiagramRenderer = useMemo(() => createDiagramRendererLoader(app), [app])
  const [host, setHost] = useState(() => app.getHostContext())
  const [displayError, setDisplayError] = useState("")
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
  const control = host?.availableDisplayModes?.includes(nextMode) && <>
    <Button variant="ghost" size="sm" onClick={async () => {
      setDisplayError("")
      try {
        const result = await app.requestDisplayMode({ mode: nextMode })
        setHost((current) => ({ ...current, displayMode: result.mode }))
      } catch {
        setDisplayError("The host could not change the display mode.")
      }
    }}>{nextMode === "fullscreen" ? "Fullscreen" : "Exit fullscreen"}</Button>
    {displayError && <span role="status" className="text-xs">{displayError}</span>}
  </>
  return <ThemeProvider hostTheme={host?.theme}>
    {!entry ? <p className="p-6" role="status">Opening Epic Workspace...</p>
      : entry.mode === "setup" ? <WorkspaceSetup key={entry.draftId} entry={entry} gateway={gateway} displayControl={control} onOpenWorkspace={onOpenWorkspace} />
      : <WorkspaceDiagramRenderer.Provider value={loadDiagramRenderer}>
        <App key={workspaceId} gateway={gateway} workspace={entry.workspace} workspaces={entry.workspaces}
          onSelectWorkspace={onOpenWorkspace} reviewsAvailable={entry.reviewsAvailable} domainDrivenDesignAvailable={entry.domainDrivenDesignAvailable} displayControl={control} />
      </WorkspaceDiagramRenderer.Provider>}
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

function WorkspaceView() {
  const [entry, setEntry] = useState<WorkspaceEntry | null>(null)
  const [launchError, setLaunchError] = useState("")
  const { app, isConnected, error } = useApp({
    appInfo: { name: "epic-workspace", title: "Epic Workspace", version: "1.0.0" },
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
        if (data?.mode === "setup" && typeof data.firstWorkspace === "boolean" && typeof data.draftId === "string") {
          setEntry({ mode: "setup", firstWorkspace: data.firstWorkspace, draftId: data.draftId, workspace, workspaces, reviewsAvailable, domainDrivenDesignAvailable })
        } else if (data?.mode === "workspace") {
          setEntry({ mode: "workspace", workspace, workspaces, reviewsAvailable, domainDrivenDesignAvailable })
        } else {
          setLaunchError("Epic did not return a workspace entry.")
          return
        }
        setLaunchError("")
      })
    },
  })

  if (error) return <p className="p-6" role="alert">Could not connect to Epic Workspace: {error.message}</p>
  if (launchError) return <p className="p-6" role="alert">{launchError}</p>
  if (!isConnected || !app) return <p className="p-6" role="status">Connecting to Epic Workspace...</p>
  return <ConnectedWorkspace app={app} entry={entry} onOpenWorkspace={workspace => setEntry(current =>
    current && {
      mode: "workspace",
      workspace,
      workspaces: workspace && !current.workspaces.some(item => item.id === workspace.id) ? [...current.workspaces, workspace] : current.workspaces,
      reviewsAvailable: current.reviewsAvailable,
      domainDrivenDesignAvailable: current.domainDrivenDesignAvailable,
    })} />
}

createRoot(document.getElementById("root")!).render(
  <StrictMode>
    {window.parent === window
      ? <p className="p-6">Open Epic Workspace from an MCP Apps host using workspace_open or create_workspace.</p>
      : <WorkspaceView />}
  </StrictMode>,
)
