import { useToolRead } from "@epic/web-features/tool-read"
import type { createWorkspaceTools } from "./workspace-tools"

export function useWorkspaceRepositoryCatalog(gateway: ReturnType<typeof createWorkspaceTools>, workspaceId?: string) {
  return useToolRead(workspaceId ? ["workspace_repositories_list", workspaceId] : null,
    signal => gateway.listRepositories(signal),
    { keepLastOn: error => error.code === "MOD101" || error.kind === "transport" || error.kind === "host-refused" })
}
