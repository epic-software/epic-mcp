import { StrictMode } from "react"
import { createRoot } from "react-dom/client"
import { initializeTheme } from "@epic/web-ui/theme"
import { loadEpicBrandFont } from "@epic/web-ui/brand-font"
import { ConnectEpic } from "./shell/connect"
import "./index.css"

// The app sandbox can reject font URL loads.
loadEpicBrandFont()
initializeTheme()

createRoot(document.getElementById("root")!).render(
  <StrictMode>
    {window.parent === window
      ? <p className="p-6">Open Epic from an MCP Apps host using epic_open.</p>
      : <ConnectEpic />}
  </StrictMode>,
)
