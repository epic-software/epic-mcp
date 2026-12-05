import { createRoot } from "react-dom/client"
import { useApp } from "@modelcontextprotocol/ext-apps/react"
import { ModuleErrorBoundary } from "@epic/web-ui/components/module-error-boundary"
import { McpHostTheme, useMcpHostContext } from "@epic/web-ui/components/mcp-host-theme"
import { ModelContextProvider, useModelContext } from "@epic/web-ui/components/model-context"
import type { App } from "@modelcontextprotocol/ext-apps"
import { initializeTheme } from "@epic/web-ui/theme"
import { ConnectedIndex } from "./connected-index"
import "./index.css"

function IndexView() {
  const { app, isConnected, error } = useApp({
    appInfo: { name: "epic-index", title: "Epic Index", version: "1.0.0" },
    capabilities: {},
    strict: true,
  })

  if (error) return <p className="p-6" role="alert">Could not connect to Epic Index. {error.message}</p>
  if (!isConnected || !app) return <p className="p-6" role="status">Connecting to Epic Index…</p>
  return <StandaloneIndex app={app} />
}

function StandaloneIndex({ app }: { app: App }) {
  const [host] = useMcpHostContext(app)
  // The Index page reports what is open in it. The provider sends that to the model when the host takes it.
  return <McpHostTheme host={host}><ModelContextProvider app={app}><IndexModuleContext /><ConnectedIndex app={app} /></ModelContextProvider></McpHostTheme>
}

function IndexModuleContext() {
  useModelContext("module", { view: "Index" })
  return null
}

initializeTheme()
createRoot(document.getElementById("root")!).render(window.parent === window
  ? <p className="p-6">Open Epic from an MCP Apps host using epic_open.</p>
  : <ModuleErrorBoundary name="Index"><IndexView /></ModuleErrorBoundary>)
