import type { WorkspaceSelectionSource } from "@epic/web-ui/contracts"
import type { ModelContextPart, OpenItem } from "@epic/web-ui/model-context"

type Named = { id: string; name: string }

function workspaceItem(workspace: Named, selectionSource?: WorkspaceSelectionSource): OpenItem {
  return { kind: "workspace", title: workspace.name, ids: { workspaceId: workspace.id }, ...(selectionSource && { selectionSource }) }
}

// Which Epic module the person is in, and the workspace it works on. Index names its own workspace on its page.
export function epicModuleContext({ module, workspace, setup, selectionSource }: {
  module: "workspace" | "index" | "designer" | "backlog" | null
  workspace?: Named
  setup?: boolean
  selectionSource?: WorkspaceSelectionSource
}): ModelContextPart | undefined {
  if (!module) return undefined
  if (module === "backlog") return { view: "Backlog" }
  if (module === "index") return { view: "Index" }
  return {
    view: module === "designer" ? "Designer" : setup ? "Workspace setup" : "Workspace",
    items: workspace && !setup ? [workspaceItem(workspace, selectionSource)] : [],
  }
}
