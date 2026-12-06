import { useMemo } from "react"
import type { EpicBridge } from "@epic/web-ui/contracts"
import { createIndexGateway } from "./gateway"
import { createMermaidRenderer } from "@epic/web-ui/diagram-renderer"
import { IndexDiagramRenderer, IndexLinkOpener } from "./index-markdown"
import { IndexApp, type IndexAppRoute } from "./index-app"
import { IndexEmbedded } from "./index-layout"
import type { IndexLocation } from "./index-navigation"

export function ConnectedIndex({ app, workspaceId, route, onRoute }: {
  app: EpicBridge
  workspaceId?: string
  route?: IndexAppRoute
  onRoute?: (location: IndexLocation) => void
}) {
  const workspaceScope = useMemo(() => workspaceId ? { id: workspaceId } : undefined, [workspaceId])
  const gateway = useMemo(() => createIndexGateway(app), [app])
  const renderDiagram = useMemo(() => createMermaidRenderer(app), [app])
  return <IndexEmbedded.Provider value={onRoute !== undefined}>
    <IndexDiagramRenderer.Provider value={renderDiagram}>
      <IndexLinkOpener.Provider value={gateway.openExternalLink}>
        <IndexApp gateway={gateway} workspaceScope={workspaceScope} route={route} onRoute={onRoute} />
      </IndexLinkOpener.Provider>
    </IndexDiagramRenderer.Provider>
  </IndexEmbedded.Provider>
}
