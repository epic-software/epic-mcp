import type { LinkBridge, ToolBridge } from "../src/tools/tool-client.ts"
import { createWorkspaceTools } from "../src/features/workspace/workspace-tools.ts"
import { createSettingsTools } from "../src/features/workspace/settings-tools.ts"
import { createReviewTools } from "../src/features/reviews/review-tools.ts"
import { createWorkspaceLinkTools } from "../src/shell/workspace-links.ts"

export function createMcpWorkspaceGateway(bridge: ToolBridge & LinkBridge, workspaceId?: string) {
  return {
    ...createWorkspaceTools(bridge, workspaceId),
    ...createSettingsTools(bridge),
    ...createReviewTools(bridge, workspaceId),
    ...createWorkspaceLinkTools(bridge),
  }
}
