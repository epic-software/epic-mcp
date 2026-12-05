// The workspace and index every Index fixture starts from.
export const workspace = { id: "workspace", name: "Workspace", code: "WS" }
export const index = { workspaceId: workspace.id, shortKey: "KB", title: "Knowledge", description: "" }
export const indexes = [index]
export const catalog = { workspaces: [workspace], indexes, folders: [], documents: [] }
