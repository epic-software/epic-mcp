import { page, type EpicFeature, type PageContext } from "@epic/web-ui/contracts"
import { href } from "@epic/web-ui/router"
import { DesignerView } from "./designer-view"
import { designerContext, designerHome, designerScenario } from "./routes"

function render({ contextId, scenarioId }: { contextId?: string; scenarioId?: string }, { workspace, services }: PageContext) {
  return workspace && <DesignerView app={services.bridge} workspace={workspace} contextId={contextId} scenarioId={scenarioId} />
}

export const designerFeature: EpicFeature = {
  id: "designer", view: "designer", title: "Designer", home: href(designerHome, {}),
  pages: [
    page(designerHome, { needsWorkspace: true }, render),
    page(designerContext, { needsWorkspace: true }, render),
    page(designerScenario, { needsWorkspace: true }, render),
  ],
}
