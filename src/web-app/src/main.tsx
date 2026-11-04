import { StrictMode, useEffect, useMemo, useRef, useState } from "react"
import { createRoot } from "react-dom/client"
import { useApp, useHostStyleVariables } from "@modelcontextprotocol/ext-apps/react"
import type { App as McpApp, McpUiHostContext } from "@modelcontextprotocol/ext-apps"

import { App } from "@/App"
import { IndexPage } from "@/components/index-page"
import { Button } from "@/components/ui/button"
import { createMcpWorkspaceGateway } from "@/lib/mcp-workspace-gateway"
import { createDiagramRendererLoader, WorkspaceDiagramRenderer } from "@/lib/workspace-diagram-renderer"
import "@/index.css"

function ConnectedWorkspace({ app }: { app: McpApp }) {
  const gateway = useMemo(() => createMcpWorkspaceGateway(app), [app])
  const loadDiagramRenderer = useMemo(() => createDiagramRendererLoader(app), [app])
  const [host, setHost] = useState(() => app.getHostContext())
  const [displayError, setDisplayError] = useState("")
  useEffect(() => {
    const update = (change: McpUiHostContext) => setHost((current) => ({ ...current, ...change }))
    app.addEventListener("hostcontextchanged", update)
    return () => app.removeEventListener("hostcontextchanged", update)
  }, [app])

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
  return <WorkspaceDiagramRenderer.Provider value={loadDiagramRenderer}>
    <App gateway={gateway} displayControl={control} renderIndexPage={(onTrail, toolbar) => <IndexPage app={app} onTrail={onTrail} toolbar={toolbar} />} />
  </WorkspaceDiagramRenderer.Provider>
}

function WorkspaceView() {
  const { app, isConnected, error } = useApp({
    appInfo: { name: "epic-workspace", title: "Epic Workspace", version: "1.0.0" },
    capabilities: { availableDisplayModes: ["inline", "fullscreen"] },
    strict: true,
  })
  useHostStyleVariables(app)

  if (error) return <p className="p-6" role="alert">Could not connect to Epic Workspace: {error.message}</p>
  if (!isConnected || !app) return <p className="p-6" role="status">Connecting to Epic Workspace...</p>
  return <ConnectedWorkspace app={app} />
}

createRoot(document.getElementById("root")!).render(
  <StrictMode>
    {window.parent === window
      ? <p className="p-6">Open Epic Workspace from an MCP Apps host using the workspace_open tool.</p>
      : <WorkspaceView />}
  </StrictMode>,
)
