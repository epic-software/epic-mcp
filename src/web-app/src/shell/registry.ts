import { workspaceFeature } from "../features/workspace/module"
import { reviewsFeature } from "../features/reviews/module"
import { designerFeature } from "../features/designer/module"
import { indexFeature } from "../features/index/module"
import type { ViewId } from "@epic/web-ui/router"
import type { EpicFeature, FeatureRequirement } from "@epic/web-ui/contracts"
import type { EpicView } from "./routes"

const features: readonly EpicFeature[] = [reviewsFeature, workspaceFeature, designerFeature, indexFeature]

/** Each feature's availability is decided here once; page resolution, navigation and scopes read it. */
export function enabledViews(enabled: readonly ViewId[], available: Readonly<Record<FeatureRequirement, boolean>>): EpicView[] {
  return enabled.flatMap(id => {
    const view = features.filter(feature => feature.view === id)
      .map(feature => ({ ...feature, enabled: !feature.requires || available[feature.requires] }))
    const home = view.find(feature => feature.home && feature.title)
    return home?.home && home.title ? [{ id, title: home.title, home: home.home, usesWorkspaceEntry: home.usesWorkspaceEntry, showsNavigation: home.showsNavigation, features: view }] : []
  })
}
