import { useEffect, useMemo, useState, type ReactNode } from "react"
import { applyHostStyleVariables, type App, type McpUiHostContext } from "@modelcontextprotocol/ext-apps"
import { ThemeProvider } from "@epic/web-ui/components/theme-provider"
import type { Theme } from "@epic/web-ui/theme"
import { createIndexGateway } from "./gateway"
import { createIndexDiagramRenderer, IndexDiagramRenderer, IndexLinkOpener } from "./index-markdown"
import { IndexApp } from "./index-app"
import { IndexLayoutControls } from "./index-layout"

export function ConnectedIndex({ app, moduleControl, workspaceScope }: { app: App; moduleControl?: ReactNode; workspaceScope?: { id: string } }) {
  const [hostTheme, setHostTheme] = useState<Theme>()
  const gateway = useMemo(() => createIndexGateway(app), [app])
  const renderDiagram = useMemo(() => createIndexDiagramRenderer(app), [app])

  useEffect(() => {
    function applyContext(context?: McpUiHostContext) {
      if (context?.theme) setHostTheme(context.theme)
      if (context?.styles?.variables) applyHostStyleVariables(context.styles.variables)
    }
    applyContext(app.getHostContext())
    app.addEventListener("hostcontextchanged", applyContext)
    return () => app.removeEventListener("hostcontextchanged", applyContext)
  }, [app])

  return <ThemeProvider hostTheme={hostTheme}>
    <IndexLayoutControls.Provider value={moduleControl}>
      <IndexDiagramRenderer.Provider value={renderDiagram}>
        <IndexLinkOpener.Provider value={gateway.openExternalLink}>
          <IndexApp gateway={gateway} workspaceScope={workspaceScope} />
        </IndexLinkOpener.Provider>
      </IndexDiagramRenderer.Provider>
    </IndexLayoutControls.Provider>
  </ThemeProvider>
}
