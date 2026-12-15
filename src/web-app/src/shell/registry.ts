import { workspaceFeature } from "../features/workspace/module"
import { reviewsFeature } from "../features/reviews/module"
import { backlogFeature, connectedBacklogFeature } from "../features/backlog/module"
import { designerFeature } from "../features/designer/module"
import { connectedIndexFeature, indexFeature } from "../features/index/module"
import type { ViewId } from "@epic/web-ui/router"
import type { EpicFeature, FeatureRequirement } from "@epic/web-ui/contracts"
import type { EpicView } from "./routes"

// Within a view the order is the order in which addresses are resolved, so a feature with the narrower addresses comes first.
const features: readonly EpicFeature[] = [reviewsFeature, workspaceFeature, designerFeature, connectedIndexFeature, indexFeature, connectedBacklogFeature, backlogFeature]

/** Each feature's availability is decided here once; page resolution, navigation and scopes read it. */
export function enabledViews(enabled: readonly ViewId[], available: Readonly<Record<FeatureRequirement, boolean>>): EpicView[] {
  return enabled.flatMap(id => {
    const view = features.filter(feature => feature.view === id)
      .map(feature => ({ ...feature, enabled: !feature.requires || available[feature.requires] }))
    const home = view.find(feature => feature.home && feature.title)
    return home?.home && home.title ? [{ id, title: home.title, home: home.home, usesWorkspaceEntry: home.usesWorkspaceEntry, showsNavigation: home.showsNavigation, features: view }] : []
  })
}
