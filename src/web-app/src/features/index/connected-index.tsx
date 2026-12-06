import { useMemo } from "react"
import type { EpicBridge, WorkspaceIdentity } from "@epic/web-ui/contracts"
import { createIndexGateway } from "./gateway"
import { createMermaidRenderer } from "@epic/web-ui/diagram-renderer"
import { IndexDiagramRenderer, IndexLinkOpener } from "./index-markdown"
import { IndexApp } from "./index-app"
import type { IndexRoute } from "./index-navigation"

export function ConnectedIndex({ app, workspaceId, chosen, unavailable, route, onRoute, onWorkspaces, onCreatedWorkspace }: {
  app: EpicBridge
  workspaceId?: string
  chosen: boolean
  unavailable: boolean
  route: IndexRoute
  onRoute: (route: IndexRoute) => void
  onWorkspaces: (workspaces: WorkspaceIdentity[]) => void
  onCreatedWorkspace: (workspaceId: string) => void
}) {
  const workspaceScope = useMemo(() => workspaceId ? { id: workspaceId } : undefined, [workspaceId])
  const gateway = useMemo(() => createIndexGateway(app), [app])
  const renderDiagram = useMemo(() => createMermaidRenderer(app), [app])
  return <IndexDiagramRenderer.Provider value={renderDiagram}>
    <IndexLinkOpener.Provider value={gateway.openExternalLink}>
      <IndexApp gateway={gateway} workspaceScope={workspaceScope} chosen={chosen} workspaceUnavailable={unavailable}
        route={route} onRoute={onRoute} onWorkspaces={onWorkspaces} onCreatedWorkspace={onCreatedWorkspace} />
    </IndexLinkOpener.Provider>
  </IndexDiagramRenderer.Provider>
}
