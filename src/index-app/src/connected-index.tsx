import { useMemo, type ReactNode } from "react"
import type { App } from "@modelcontextprotocol/ext-apps"
import { createIndexGateway } from "./gateway"
import { createIndexDiagramRenderer, IndexDiagramRenderer, IndexLinkOpener } from "./index-markdown"
import { IndexApp } from "./index-app"
import { IndexLayoutControls } from "./index-layout"

export function ConnectedIndex({ app, moduleControl, workspaceScope }: { app: App; moduleControl?: ReactNode; workspaceScope?: { id: string } }) {
  const gateway = useMemo(() => createIndexGateway(app), [app])
  const renderDiagram = useMemo(() => createIndexDiagramRenderer(app), [app])

  return <IndexLayoutControls.Provider value={moduleControl}>
    <IndexDiagramRenderer.Provider value={renderDiagram}>
      <IndexLinkOpener.Provider value={gateway.openExternalLink}>
        <IndexApp gateway={gateway} workspaceScope={workspaceScope} />
      </IndexLinkOpener.Provider>
    </IndexDiagramRenderer.Provider>
  </IndexLayoutControls.Provider>
}
