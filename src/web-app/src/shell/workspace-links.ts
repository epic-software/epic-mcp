import type { WorkspaceContext } from "@epic/web-ui/contracts"
import type { ToolBridge } from "@epic/web-ui/tools"
import { workspaceContextSelection } from "./workspace-context-payload.ts"
import { workspaceToolClient } from "../lib/workspace-tool-client.ts"

/** The parser of each workspace link tool the shell calls. Every call below takes it from here. */
export const workspaceLinkParsers = {
  workspace_context_link_app: workspaceContextSelection,
  workspace_context_unlink: workspaceContextSelection,
}

export function createWorkspaceLinkTools(bridge: ToolBridge) {
  const { call } = workspaceToolClient(bridge, workspaceLinkParsers)
  return {
    linkWorkspaceContext: (workspaceId: string, context: WorkspaceContext, scope: "thread" | "project", signal?: AbortSignal, confirmed?: boolean) =>
      call("workspace_context_link_app", { workspaceId, context, scope, ...(confirmed ? { confirmed: true } : {}) }, signal),
    unlinkWorkspaceContext: (context: WorkspaceContext, scope: "thread" | "project", signal?: AbortSignal) =>
      call("workspace_context_unlink", { context, scope }, signal),
  }
}
