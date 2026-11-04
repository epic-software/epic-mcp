type Workspace = { id: string; name: string; code: string }
export type KnowledgeIndex = { workspaceId: string; shortKey: string; title: string; description: string }
export type IndexFolder = { id: string; workspaceId: string; indexKey: string; name: string }
export type IndexDocument = { id: string; folderId: string; title: string; description: string; originalFileName: string }
export type IndexCatalog = { workspaces: Workspace[]; indexes: KnowledgeIndex[]; folders: IndexFolder[]; documents: IndexDocument[] }

export type IndexLocation =
  | { view: "home" }
  | { view: "workspace"; workspaceId: string }
  | { view: "index"; key: string; documentId?: string }

export type IndexDestination = "home" | "workspace" | "upload"
export type IndexCrumb = { title: string; destination?: IndexDestination }

export function indexKey(index: KnowledgeIndex) {
  return index.workspaceId + "/" + index.shortKey
}

export function indexView(catalog: IndexCatalog | undefined, location: IndexLocation) {
  const allIndexes = catalog?.indexes ?? []
  const indexes = location.view === "workspace"
    ? allIndexes.filter((item) => item.workspaceId === location.workspaceId)
    : allIndexes
  const index = location.view === "index" ? indexes.find((item) => indexKey(item) === location.key)
    : location.view === "home" && indexes.length === 1 ? indexes[0] : undefined
  const workspaceId = location.view === "workspace" ? location.workspaceId : index?.workspaceId
  const workspace = catalog?.workspaces.find((item) => item.id === workspaceId)
  const folders = catalog?.folders.filter((item) => item.workspaceId === index?.workspaceId && item.indexKey === index?.shortKey) ?? []
  const documents = catalog?.documents.filter((item) => folders.some((folder) => folder.id === item.folderId)) ?? []
  const activeDocument = location.view === "index" ? documents.find((item) => item.id === location.documentId) : undefined

  const trail: IndexCrumb[] = []
  if (workspace) {
    trail.push({ title: "Index", destination: "home" })
    trail.push({ title: workspace.name, destination: index ? "workspace" : undefined })
    if (index) {
      trail.push({ title: index.title, destination: activeDocument ? "upload" : undefined })
      if (activeDocument) trail.push({ title: activeDocument.title })
    }
  }

  return { indexes, index, workspace, folders, documents, activeDocument, trail }
}

export function indexDestination(destination: unknown, index: KnowledgeIndex | undefined): IndexLocation | undefined {
  if (destination === "home") return { view: "home" }
  if (destination === "workspace" && index) return { view: "workspace", workspaceId: index.workspaceId }
  if (destination === "upload" && index) return { view: "index", key: indexKey(index) }
}

export function parseIndexTrail(value: unknown): IndexCrumb[] | undefined {
  if (!Array.isArray(value) || value.length > 4) return
  const trail: IndexCrumb[] = []
  for (const crumb of value) {
    if (!crumb || typeof crumb !== "object" || typeof crumb.title !== "string" || !crumb.title.trim()) return
    const { title, destination } = crumb
    if (destination !== undefined && destination !== "home" && destination !== "workspace" && destination !== "upload") return
    trail.push({ title, destination })
  }
  return trail
}
