import { useEffect, useState } from "react"
import { page, type EpicFeature, type PageContext } from "@epic/web-ui/contracts"
import { href } from "@epic/web-ui/router"
import { Page } from "@epic/web-ui/chrome/page"
import { Button } from "@epic/web-ui/components/button"
import { useToolRead } from "@epic/web-ui/tool-read"
import { callDesigner } from "./designer-gateway"
import { DesignerView } from "./designer-view"
import { designerContext, designerHome, designerScenario } from "./routes"

function render({ contextId, scenarioId }: { contextId?: string; scenarioId?: string }, context: PageContext) {
  const { workspace, services } = context
  return workspace ? <DesignerView app={services.bridge} workspace={workspace} contextId={contextId} scenarioId={scenarioId} />
    : <DesignerWorkspaceChoice context={context} />
}

function DesignerWorkspaceChoice({ context }: { context: PageContext }) {
  const [requested, setRequested] = useState(false)
  const { workspaces, workspaceUnavailable, discoverWorkspaces, services } = context
  const catalog = useToolRead(requested ? ["designer_workspace_list"] : null,
    signal => callDesigner(services.bridge, "designer_workspace_list", {}, signal))
  const discovered = catalog.data?.workspaces
  useEffect(() => { if (discovered) discoverWorkspaces(discovered) }, [discovered, discoverWorkspaces])
  return <Page title="Designer"><div className="space-y-3 p-6">
    {catalog.error ? <p role="alert">{catalog.error.message}</p> : <p role={workspaceUnavailable ? "alert" : "status"}>
      {workspaceUnavailable ? "The requested workspace is unavailable."
        : workspaces?.length ? "Select a workspace." : "No workspace is available to this Epic host."}
    </p>}
    <Button type="button" variant="outline" disabled={catalog.status === "loading"} aria-busy={catalog.status === "loading"} onClick={() => {
      if (requested) catalog.reload()
      else setRequested(true)
    }}>Refresh workspaces</Button>
  </div></Page>
}

export const designerFeature: EpicFeature = {
  id: "designer", view: "designer", title: "Designer", home: href(designerHome, {}),
  pages: [
    page(designerHome, {}, render),
    page(designerContext, {}, render),
    page(designerScenario, {}, render),
  ],
}
