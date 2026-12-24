import { useEffect, useState } from "react"
import { page, type EpicFeature, type PageContext } from "../../contracts/epic-module.ts"
import { href } from "@epic/web-ui/router"
import { WorkspaceUnavailable } from "../../lib/workspace-unavailable"
import { Page } from "@epic/web-ui/chrome/page"
import { Button } from "@epic/web-ui/components/button"
import { useToolRead } from "@epic/web-features/tool-read"
import { callDesigner } from "./designer-gateway"
import { DesignerView } from "./designer-view"
import { designerContext, designerHome, designerScenario } from "./routes"

function render({ contextId, scenarioId }: { contextId?: string; scenarioId?: string }, context: PageContext) {
  return <DesignerView app={context.services.bridge} workspace={context.workspace!} workspaceScope={context.scopes.workspace}
    contextId={contextId} scenarioId={scenarioId} />
}

function DesignerWorkspaceChoice({ context }: { context: PageContext }) {
  const [requested, setRequested] = useState(false)
  const { workspaceUnavailable, workspaces, discoverWorkspaces, services } = context
  const catalog = useToolRead(requested ? ["designer_workspace_list"] : null,
    signal => callDesigner(services.bridge, "designer_workspace_list", {}, signal))
  const discovered = catalog.data?.workspaces
  useEffect(() => { if (discovered) discoverWorkspaces(discovered) }, [discovered, discoverWorkspaces])
  return <Page title="Designer"><div className="space-y-3 p-6">
    {catalog.error && <p role="alert">{catalog.error.message}</p>}
    {!catalog.error && <WorkspaceUnavailable context={{ workspaceUnavailable, workspaces, catalogError: context.catalogError }} />}
    <Button type="button" variant="outline" disabled={catalog.status === "loading"} aria-busy={catalog.status === "loading"} onClick={() => {
      if (requested) catalog.reload()
      else setRequested(true)
    }}>Refresh workspaces</Button>
  </div></Page>
}

const workspaceRequired = { missingWorkspace: (context: PageContext) => <DesignerWorkspaceChoice context={context} /> }

export const designerFeature: EpicFeature = {
  view: "designer", title: "Designer", home: href(designerHome, {}),
  pages: [
    page(designerHome, workspaceRequired, render),
    page(designerContext, workspaceRequired, render),
    page(designerScenario, workspaceRequired, render),
  ],
}
