import type { WorkspaceContext } from "../contracts/epic-module.ts"
import type { ToolBridge } from "../tools/tool-client.ts"
import { shape, text } from "@epic/web-ui/payload"
import { workspaceContextSelection } from "./workspace-context-payload.ts"
import { workspaceToolClient } from "../lib/workspace-tool-client.ts"

/** The parser of each workspace link tool the shell calls. Every call below takes it from here. */
export const workspaceLinkParsers = {
  workspace_context_link_app: workspaceContextSelection,
  workspace_context_unlink: workspaceContextSelection,
  workspace_remember: shape<{ workspaceId: string }>({ workspaceId: text }),
}

export function createWorkspaceLinkTools(bridge: ToolBridge) {
  const { call } = workspaceToolClient(bridge, workspaceLinkParsers)
  let saved = Promise.resolve()
  return {
    rememberWorkspace(workspaceId: string, context?: WorkspaceContext) {
      // Keep successive opens in order if the person switches again before the preference is saved.
      saved = saved.then(async () => {
        await call("workspace_remember", { workspaceId, ...(context && { context }) })
      }).catch((error: unknown) => {
        // The selected workspace stays usable without the fallback. A refusal or a result this view cannot read must still leave a trace.
        console.warn("Epic could not remember the opened workspace.", error)
      })
    },
    linkWorkspaceContext: (workspaceId: string, context: WorkspaceContext, scope: "thread" | "project", signal?: AbortSignal, confirmed?: boolean) =>
      call("workspace_context_link_app", { workspaceId, context, scope, ...(confirmed ? { confirmed: true } : {}) }, signal),
    unlinkWorkspaceContext: (context: WorkspaceContext, scope: "thread" | "project", signal?: AbortSignal) =>
      call("workspace_context_unlink", { context, scope }, signal),
  }
}
