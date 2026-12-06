import type { EpicFeature } from "@epic/web-ui/contracts"
import { ReviewsView, WorkspaceReviewScope } from "./reviews-view"
import { reviewPages } from "./routes"

export const reviewsFeature: EpicFeature = {
  view: "workspace", requires: "reviews", Scope: WorkspaceReviewScope,
  pages: reviewPages(() => <ReviewsView />),
}
