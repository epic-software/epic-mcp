import { StrictMode, useEffect, useMemo, useRef, useState } from "react"
import { createRoot } from "react-dom/client"
import { useApp } from "@modelcontextprotocol/ext-apps/react"
import { applyHostStyleVariables } from "@modelcontextprotocol/ext-apps"
import type { App as McpApp, McpUiHostContext } from "@modelcontextprotocol/ext-apps"

import { App } from "@/App"
import { ThemeProvider } from "@/components/theme-provider"
import { initializeTheme } from "@/lib/theme"
import { IndexPage } from "@/components/index-page"
import { Button } from "@/components/ui/button"
import { WorkspaceSetup } from "@/components/workspace-setup"
import { createMcpWorkspaceGateway, type WorkspaceEntry } from "@/lib/mcp-workspace-gateway"
import type { WorkspaceIdentity } from "@/lib/workspace-gateway"
import { createDiagramRendererLoader, WorkspaceDiagramRenderer } from "@/lib/workspace-diagram-renderer"
import "@/index.css"
import silkscreen from "@/assets/silkscreen-latin-400.woff2?inline"

// Register the bundled bytes because the app sandbox can reject font URL loads.
const brandFontBytes = Uint8Array.from(atob(silkscreen.split(",")[1]), character => character.charCodeAt(0))
document.fonts.add(new FontFace("Silkscreen", brandFontBytes, { style: "normal", weight: "400", display: "swap" }))

initializeTheme()

function ConnectedWorkspace({ app, entry, onOpenWorkspace }: { app: McpApp; entry: WorkspaceEntry | null; onOpenWorkspace: (workspace?: WorkspaceIdentity) => void }) {
  const gateway = useMemo(() => createMcpWorkspaceGateway(app), [app])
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
        <App gateway={gateway} workspace={entry.workspace} findingsAvailable={entry.findingsAvailable} displayControl={control} renderIndexPage={(onTrail, toolbar) => <IndexPage app={app} onTrail={onTrail} toolbar={toolbar} />} />
      </WorkspaceDiagramRenderer.Provider>}
  </ThemeProvider>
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
        const identity = data?.workspace as Partial<WorkspaceIdentity> | null | undefined
        const workspace = identity && typeof identity.id === "string" && typeof identity.code === "string" && typeof identity.name === "string"
          ? { id: identity.id, code: identity.code, name: identity.name } : undefined
        const findingsAvailable = data?.findingsAvailable === true
        if (data?.mode === "setup" && typeof data.firstWorkspace === "boolean" && typeof data.draftId === "string") {
          setEntry({ mode: "setup", firstWorkspace: data.firstWorkspace, draftId: data.draftId, workspace, findingsAvailable })
        } else if (data?.mode === "workspace") {
          setEntry({ mode: "workspace", workspace, findingsAvailable })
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
    current && { mode: "workspace", workspace, findingsAvailable: current.findingsAvailable })} />
}

createRoot(document.getElementById("root")!).render(
  <StrictMode>
    {window.parent === window
      ? <p className="p-6">Open Epic Workspace from an MCP Apps host using workspace_open or create_workspace.</p>
      : <WorkspaceView />}
  </StrictMode>,
)
