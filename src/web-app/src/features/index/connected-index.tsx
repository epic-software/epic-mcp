import { useMemo } from "react"
import type { EpicBridge } from "@epic/web-ui/contracts"
import { createIndexGateway } from "./gateway"
import { createMermaidRenderer } from "@epic/web-ui/diagram-renderer"
import { IndexDiagramRenderer, IndexLinkOpener } from "./index-markdown"
import { IndexApp } from "./index-app"
import type { IndexRoute } from "./index-navigation"

export function ConnectedIndex({ app, workspaceId, ownWorkspaceChoice, route, onRoute }: {
  app: EpicBridge
  workspaceId?: string
  ownWorkspaceChoice: boolean
  route: IndexRoute
  onRoute: (route: IndexRoute) => void
}) {
  const workspaceScope = useMemo(() => workspaceId ? { id: workspaceId } : undefined, [workspaceId])
  const gateway = useMemo(() => createIndexGateway(app), [app])
  const renderDiagram = useMemo(() => createMermaidRenderer(app), [app])
  return <IndexDiagramRenderer.Provider value={renderDiagram}>
    <IndexLinkOpener.Provider value={gateway.openExternalLink}>
      <IndexApp gateway={gateway} workspaceScope={workspaceScope} ownWorkspaceChoice={ownWorkspaceChoice} route={route} onRoute={onRoute} />
    </IndexLinkOpener.Provider>
  </IndexDiagramRenderer.Provider>
}
