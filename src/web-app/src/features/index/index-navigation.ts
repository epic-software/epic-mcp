export type Workspace = { id: string; name: string; code: string }
export type KnowledgeIndex = { workspaceId: string; shortKey: string; title: string; description: string }
export type IndexFolder = { id: string; workspaceId: string; indexKey: string; name: string }
export type IndexDocument = { id: string; folderId: string; title: string; description: string; originalFileName: string }
export type IndexScope = Pick<KnowledgeIndex, "workspaceId" | "shortKey">
export type IndexCatalog = { workspaces: Workspace[]; indexes: KnowledgeIndex[] }
export type IndexSources = { folders: IndexFolder[]; documents: IndexDocument[] }

/**
 * The storage a page names in its address. A page that names none shows the installation's own storage: the host of
 * a connected installation, the database on this PC otherwise.
 */
export type IndexStorage = "local"

/**
 * The storage a call names, as the Index tools take it in their storage argument. A page of a connected installation
 * names one in every call, because the server refuses a write there that names none.
 */
export type NamedStorage = "connected" | IndexStorage

/** Index detail hashes keep their owner so an old link cannot open a different index. */
export type IndexLocation =
  | { view: "home" }
  | { view: "index"; workspaceId: string; shortKey: string }
  | { view: "sources"; workspaceId: string; shortKey: string; documentId?: string }

export type IndexDestination = "workspace" | "index" | "upload"
type IndexCrumb = { title: string; destination?: IndexDestination }

export function indexKey(index: IndexScope) {
  return index.workspaceId + "/" + index.shortKey
}

const emptySources: IndexSources = { folders: [], documents: [] }

export function indexDocuments(sources: IndexSources | undefined, index: IndexScope) {
  if (!sources) return emptySources
  const folders = sources.folders.filter((item) => item.workspaceId === index.workspaceId && item.indexKey === index.shortKey)
  const folderIds = new Set(folders.map((folder) => folder.id))
  return { folders, documents: sources.documents.filter((item) => folderIds.has(item.folderId)) }
}

/**
 * The workspace a catalog shows. A requested workspace is shown or is missing: no other one takes its place.
 * Without a request, only a storage that discovers its workspace by browsing Index shows one: the preferred workspace
 * when the catalog has it, and the first one otherwise. The caller reads against the catalog it has loaded, so the
 * answer is final in the render that has the catalog and no read starts for a workspace that a later render replaces.
 */
export function indexWorkspace(workspaces: readonly Workspace[], requested?: string, discover = false, preferred?: string) {
  if (requested) return workspaces.find(item => item.id === requested)
  if (!discover) return undefined
  return workspaces.find(item => item.id === preferred) ?? workspaces[0]
}

export function indexView(catalog: IndexCatalog | undefined, location: IndexLocation, workspaceId?: string) {
  const ownsLocation = location.view !== "home" && location.workspaceId === workspaceId
  const index = ownsLocation ? catalog?.indexes.find(item => item.workspaceId === workspaceId && item.shortKey === location.shortKey) : undefined
  const workspace = workspaceId ? catalog?.workspaces.find(item => item.id === workspaceId) : undefined
  const missing = catalog !== undefined && workspaceId !== undefined && location.view !== "home" && !index
  const indexes = catalog?.indexes.filter((item) => item.workspaceId === workspace?.id) ?? []
  const dossierIndexes = missing ? [] : location.view === "index" && index ? [index] : indexes
  return { indexes, dossierIndexes, index, workspace, missing }
}

export function sourceView(index: KnowledgeIndex | undefined, location: IndexLocation, sources: IndexSources | undefined) {
  const { folders, documents } = index ? indexDocuments(sources, index) : emptySources
  const activeDocument = location.view === "sources" ? documents.find((item) => item.id === location.documentId) : undefined

  const trail: IndexCrumb[] = []
  if (index) {
    trail.push({ title: index.title, destination: "index" })
    if (location.view === "sources") trail.push({ title: "Sources", destination: activeDocument ? "upload" : undefined })
    if (activeDocument) trail.push({ title: activeDocument.title })
  }

  return { folders, documents, activeDocument, trail }
}

export function indexDestination(destination: IndexDestination, index: KnowledgeIndex): IndexLocation {
  if (destination === "workspace") return { view: "home" }
  const { workspaceId, shortKey } = index
  return { view: destination === "index" ? "index" : "sources", workspaceId, shortKey }
}
