import { MessageSquare } from "lucide-react"
import type { EpicFeature } from "@epic/web-ui/contracts"
import { ReviewsView, WorkspaceReviewScope } from "./reviews-view"
import { checkoutReviewsHref, reviewPages } from "./routes"

export { liveReviewsFeature } from "./live-review"

export const reviewsFeature: EpicFeature = {
  view: "workspace", requires: "reviews", Scope: WorkspaceReviewScope,
  checkoutActions: [{ label: "Findings", icon: <MessageSquare aria-hidden />, href: ({ repositoryId, branch }) => checkoutReviewsHref(repositoryId, branch) }],
  pages: reviewPages((_, { section, checkoutDetails, holdWorkspaceSelection }) =>
    <ReviewsView section={section} checkoutDetails={checkoutDetails} holdWorkspaceSelection={holdWorkspaceSelection} />),
}
