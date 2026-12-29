import { Button } from "@epic/web-ui/components/button"
import type { PageContext } from "../contracts/epic-module.ts"

export function WorkspaceUnavailable({ context, workspaceError, retry }: {
  context: Pick<PageContext, "catalogError" | "workspaceUnavailable" | "workspaces">
  workspaceError?: string
  retry?: () => void
}) {
  const { catalogError, workspaceUnavailable, workspaces } = context
  const message = workspaceError ?? catalogError ?? (workspaceUnavailable ? "The requested workspace is unavailable."
    : workspaces?.length ? "Select a workspace." : "No workspace is available to this Epic host.")
  return <div className="space-y-3">
    <p role={workspaceError || catalogError || workspaceUnavailable ? "alert" : "status"}>{message}</p>
    {workspaceError && retry && <Button variant="outline" onClick={retry}>Try again</Button>}
  </div>
}
