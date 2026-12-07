import type { ModelContextPart, OpenItem } from "@epic/web-ui/model-context"

type Named = { id: string; name: string }

function workspaceItem(workspace: Named): OpenItem {
  return { kind: "workspace", title: workspace.name, ids: { workspaceId: workspace.id } }
}

// Which Epic module the person is in, and the workspace it works on. Index names its own workspace on its page.
export function epicModuleContext({ module, workspace, setup }: {
  module: "workspace" | "index" | "designer" | null
  workspace?: Named
  setup?: boolean
}): ModelContextPart | undefined {
  if (!module) return undefined
  if (module === "index") return { view: "Index" }
  return {
    view: module === "designer" ? "Designer" : setup ? "Workspace setup" : "Workspace",
    items: workspace && !setup ? [workspaceItem(workspace)] : [],
  }
}
