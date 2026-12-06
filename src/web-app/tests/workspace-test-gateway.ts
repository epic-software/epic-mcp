import type { LinkBridge, ToolBridge } from "@epic/web-ui/tools"
import { createWorkspaceTools } from "../src/features/workspace/workspace-tools.ts"
import { createSettingsTools } from "../src/features/workspace/settings-tools.ts"
import { createReviewTools } from "../src/features/reviews/review-tools.ts"
import { createWorkspaceLinkTools } from "../src/shell/workspace-links.ts"

export function createMcpWorkspaceGateway(bridge: ToolBridge & LinkBridge, workspaceId?: string, reviewsAvailable = false) {
  return {
    ...createWorkspaceTools(bridge, workspaceId),
    ...createSettingsTools(bridge),
    ...createReviewTools(bridge, workspaceId, reviewsAvailable),
    ...createWorkspaceLinkTools(bridge),
  }
}
