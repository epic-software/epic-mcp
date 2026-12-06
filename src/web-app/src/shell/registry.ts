import { workspaceFeature } from "../features/workspace/module"
import { reviewsFeature, WorkspaceReviewScope } from "../features/reviews/module"
import { designerFeature } from "../features/designer/module"
import { indexFeature } from "../features/index/module"
import type { ViewId } from "@epic/web-ui/router"
import type { EpicFeature } from "@epic/web-ui/contracts"
import type { EpicView } from "./routes"

const features: readonly EpicFeature[] = [workspaceFeature, reviewsFeature, designerFeature, indexFeature]

export function enabledViews(enabled: readonly ViewId[]): EpicView[] {
  return enabled.flatMap(id => {
    const view = features.filter(feature => feature.view === id)
    const home = view.find(feature => feature.home && feature.title)
    return home?.home && home.title ? [{ id, title: home.title, home: home.home, features: view,
      Scope: id === "workspace" ? WorkspaceReviewScope : undefined }] : []
  })
}
