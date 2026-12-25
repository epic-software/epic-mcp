import { workspaceFeature } from "../features/workspace/module"
import { liveReviewsFeature, reviewsFeature } from "../features/reviews/module"
import { backlogFeature } from "../features/backlog/module"
import { connectedDesignerFeature, designerFeature } from "../features/designer/module"
import { connectedIndexFeature, indexFeature } from "../features/index/module"
import type { ViewId } from "@epic/web-ui/router"
import type { EpicFeature, FeatureRequirement } from "../contracts/epic-module.ts"
import type { EpicView } from "./routes"

// Within a view the order is the order in which addresses are resolved, so a feature with the narrower addresses comes first.
const features: readonly EpicFeature[] = [reviewsFeature, workspaceFeature, connectedDesignerFeature, designerFeature, connectedIndexFeature, indexFeature, backlogFeature]

/** Each feature's availability is decided here once; page resolution, navigation and scopes read it. */
export function enabledViews(enabled: readonly ViewId[], available: Readonly<Record<FeatureRequirement, boolean>>): EpicView[] {
  return enabled.flatMap(id => {
    const selected = available.connected && available.reviews ? [...features, liveReviewsFeature] : features
    const view = selected.filter(feature => feature.view === id)
      .map(feature => ({ ...feature, enabled: !feature.requires || available[feature.requires] }))
    const home = view.find(feature => feature.home && feature.title)
    return home?.home && home.title ? [{ id, title: home.title, home: home.home, usesWorkspaceEntry: home.usesWorkspaceEntry, showsNavigation: home.showsNavigation, features: view }] : []
  })
}
