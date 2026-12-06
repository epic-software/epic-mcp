export type Workspace = { id: string; name: string; code: string }
export type KnowledgeIndex = { workspaceId: string; shortKey: string; title: string; description: string }
export type IndexFolder = { id: string; workspaceId: string; indexKey: string; name: string }
export type IndexDocument = { id: string; folderId: string; title: string; description: string; originalFileName: string }
export type IndexCatalog = {
  workspaces: Workspace[]
  indexes: KnowledgeIndex[]
  folders: IndexFolder[]
  documents: IndexDocument[]
}

/** Index detail hashes keep their owner so an old link cannot open a different index. */
export type IndexLocation =
  | { view: "home" }
  | { view: "index"; workspaceId: string; shortKey: string }
  | { view: "sources"; workspaceId: string; shortKey: string; documentId?: string }

export type IndexDestination = "workspace" | "index" | "upload"
type IndexCrumb = { title: string; destination?: IndexDestination }

export function indexKey(index: Pick<KnowledgeIndex, "workspaceId" | "shortKey">) {
  return index.workspaceId + "/" + index.shortKey
}

export function indexDocuments(catalog: IndexCatalog, index: KnowledgeIndex) {
  const folders = catalog.folders.filter((item) => item.workspaceId === index.workspaceId && item.indexKey === index.shortKey)
  const folderIds = new Set(folders.map((folder) => folder.id))
  return { folders, documents: catalog.documents.filter((item) => folderIds.has(item.folderId)) }
}

export function indexView(catalog: IndexCatalog | undefined, location: IndexLocation, workspaceId?: string) {
  const ownsLocation = location.view !== "home" && location.workspaceId === workspaceId
  const index = ownsLocation ? catalog?.indexes.find(item => item.workspaceId === workspaceId && item.shortKey === location.shortKey) : undefined
  const workspace = workspaceId ? catalog?.workspaces.find(item => item.id === workspaceId) : undefined
  const missing = catalog !== undefined && workspaceId !== undefined && location.view !== "home" && !index
  const indexes = catalog?.indexes.filter((item) => item.workspaceId === workspace?.id) ?? []
  const dossierIndexes = missing ? [] : location.view === "index" && index ? [index] : indexes
  const { folders, documents } = catalog && index ? indexDocuments(catalog, index) : { folders: [], documents: [] }
  const activeDocument = location.view === "sources" ? documents.find((item) => item.id === location.documentId) : undefined

  const trail: IndexCrumb[] = []
  if (workspace && index) {
    trail.push({ title: index.title, destination: "index" })
    if (location.view === "sources") trail.push({ title: "Sources", destination: activeDocument ? "upload" : undefined })
    if (activeDocument) trail.push({ title: activeDocument.title })
  }

  return { indexes, dossierIndexes, index, missing, workspace, folders, documents, activeDocument, trail }
}

export function indexDestination(destination: IndexDestination, index: KnowledgeIndex): IndexLocation {
  if (destination === "workspace") return { view: "home" }
  const { workspaceId, shortKey } = index
  return { view: destination === "index" ? "index" : "sources", workspaceId, shortKey }
}
