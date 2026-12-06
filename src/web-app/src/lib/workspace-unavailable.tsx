import type { PageContext } from "@epic/web-ui/contracts"

export function WorkspaceUnavailable({ context }: { context: Pick<PageContext, "catalogError" | "workspaceUnavailable" | "workspaces"> }) {
  const { catalogError, workspaceUnavailable, workspaces } = context
  const message = catalogError ?? (workspaceUnavailable ? "The requested workspace is unavailable."
    : workspaces?.length ? "Select a workspace." : "No workspace is available to this Epic host.")
  return <p role={catalogError || workspaceUnavailable ? "alert" : "status"}>{message}</p>
}
