import type { WorkspaceContext } from "@epic/web-ui/contracts"
import type { ToolBridge } from "@epic/web-ui/tools"
import { workspaceContextSelection } from "../lib/workspace-payloads.ts"
import { workspaceToolClient } from "../lib/workspace-tool-client.ts"

export function createWorkspaceLinkTools(bridge: ToolBridge) {
  const { call } = workspaceToolClient(bridge)
  return {
    linkWorkspaceContext: (workspaceId: string, context: WorkspaceContext, scope: "thread" | "project", signal?: AbortSignal, confirmed?: boolean) =>
      call("workspace_context_link", { workspaceId, context, scope, ...(confirmed ? { confirmed: true } : {}) }, workspaceContextSelection, signal),
    unlinkWorkspaceContext: (context: WorkspaceContext, scope: "thread" | "project", signal?: AbortSignal) =>
      call("workspace_context_unlink", { context, scope }, workspaceContextSelection, signal),
    resolveWorkspaceContext: (context: WorkspaceContext, signal?: AbortSignal) =>
      call("workspace_context_resolve", { context }, workspaceContextSelection, signal),
  }
}
