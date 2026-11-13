import { useEffect, useMemo, useState } from "react"
import { createRoot } from "react-dom/client"
import { applyHostStyleVariables, type McpUiHostContext } from "@modelcontextprotocol/ext-apps"
import { useApp } from "@modelcontextprotocol/ext-apps/react"
import { ThemeProvider } from "@epic/web-ui/components/theme-provider"
import { initializeTheme, type Theme } from "@epic/web-ui/theme"
import { createIndexGateway } from "./gateway"
import { createIndexDiagramRenderer, IndexDiagramRenderer, IndexLinkOpener } from "./index-markdown"
import { IndexApp } from "./index-app"
import "./index.css"

function IndexView() {
  const [hostTheme, setHostTheme] = useState<Theme>()
  const { app, isConnected, error } = useApp({
    appInfo: { name: "epic-index", title: "Epic Index", version: "1.0.0" },
    capabilities: {},
    strict: true,
  })
  const gateway = useMemo(() => app && isConnected ? createIndexGateway(app) : null, [app, isConnected])
  const renderDiagram = useMemo(() => app && isConnected ? createIndexDiagramRenderer(app) : undefined, [app, isConnected])

  useEffect(() => {
    if (!app || !isConnected) return
    function applyContext(context?: McpUiHostContext) {
      if (context?.theme) setHostTheme(context.theme)
      if (context?.styles?.variables) applyHostStyleVariables(context.styles.variables)
    }
    applyContext(app.getHostContext())
    app.addEventListener("hostcontextchanged", applyContext)
    return () => app.removeEventListener("hostcontextchanged", applyContext)
  }, [app, isConnected])

  if (error) return <p className="p-6" role="alert">Could not connect to Epic Index. {error.message}</p>
  if (!gateway) return <p className="p-6" role="status">Connecting to Epic Index…</p>
  return <ThemeProvider hostTheme={hostTheme}>
    <IndexDiagramRenderer.Provider value={renderDiagram}>
      <IndexLinkOpener.Provider value={gateway.openExternalLink}>
      <IndexApp gateway={gateway} />
      </IndexLinkOpener.Provider>
    </IndexDiagramRenderer.Provider>
  </ThemeProvider>
}

initializeTheme()
createRoot(document.getElementById("root")!).render(window.parent === window
  ? <p className="p-6">Open Epic Index from an MCP Apps host using index_open.</p>
  : <IndexView />)
