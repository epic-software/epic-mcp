import { createRoot } from "react-dom/client"
import { useApp } from "@modelcontextprotocol/ext-apps/react"
import { ModuleErrorBoundary } from "@epic/web-ui/components/module-error-boundary"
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
  return <ConnectedIndex app={app} />
}

initializeTheme()
createRoot(document.getElementById("root")!).render(window.parent === window
  ? <p className="p-6">Open Epic from an MCP Apps host using epic_open.</p>
  : <ModuleErrorBoundary name="Index"><IndexView /></ModuleErrorBoundary>)
