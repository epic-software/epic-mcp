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

export type IndexLocation =
  | { view: "home"; preferredWorkspaceId?: string }
  | { view: "workspace"; workspaceId: string }
  | { view: "index"; key: string }
  | { view: "sources"; key: string; documentId?: string }

/** The part of an Index location the hash holds: the scoped workspace completes it. */
export type IndexRoute = { shortKey?: string; sources?: boolean; documentId?: string }

export type IndexDestination = "workspace" | "index" | "upload"
type IndexCrumb = { title: string; destination?: IndexDestination }

export function indexKey(index: Pick<KnowledgeIndex, "workspaceId" | "shortKey">) {
  return index.workspaceId + "/" + index.shortKey
}

export function parseIndexKey(key: string) {
  const separator = key.indexOf("/")
  return { workspaceId: key.slice(0, separator), shortKey: key.slice(separator + 1) }
}

export function indexLocation(route: IndexRoute, workspaceId: string | undefined): IndexLocation {
  if (!workspaceId) return { view: "home" }
  if (!route.shortKey) return { view: "workspace", workspaceId }
  const key = indexKey({ workspaceId, shortKey: route.shortKey })
  if (!route.sources) return { view: "index", key }
  return route.documentId ? { view: "sources", key, documentId: route.documentId } : { view: "sources", key }
}

/** The route of a location, or undefined for an index that the scoped workspace does not own. */
export function indexRoute(location: IndexLocation, workspaceId: string | undefined): IndexRoute | undefined {
  if (location.view === "home" || location.view === "workspace") return {}
  const { workspaceId: owner, shortKey } = parseIndexKey(location.key)
  if (owner !== workspaceId || !shortKey) return undefined
  if (location.view === "index") return { shortKey }
  return location.documentId ? { shortKey, sources: true, documentId: location.documentId } : { shortKey, sources: true }
}

export function indexDocuments(catalog: IndexCatalog, index: KnowledgeIndex) {
  const folders = catalog.folders.filter((item) => item.workspaceId === index.workspaceId && item.indexKey === index.shortKey)
  const folderIds = new Set(folders.map((folder) => folder.id))
  return { folders, documents: catalog.documents.filter((item) => folderIds.has(item.folderId)) }
}

export function indexView(catalog: IndexCatalog | undefined, location: IndexLocation) {
  const index = location.view === "sources" || location.view === "index"
    ? catalog?.indexes.find((item) => indexKey(item) === location.key) : undefined
  const workspaceId = location.view === "home" ? location.preferredWorkspaceId
    : location.view === "workspace" ? location.workspaceId : index?.workspaceId
  const requestedWorkspace = workspaceId ? catalog?.workspaces.find((item) => item.id === workspaceId) : undefined
  const workspace = requestedWorkspace ?? (location.view === "home" || !workspaceId ? catalog?.workspaces[0] : undefined)
  const indexes = catalog?.indexes.filter((item) => item.workspaceId === workspace?.id) ?? []
  const dossierIndexes = location.view === "index" && index ? [index] : indexes
  const { folders, documents } = catalog && index ? indexDocuments(catalog, index) : { folders: [], documents: [] }
  const activeDocument = location.view === "sources" ? documents.find((item) => item.id === location.documentId) : undefined

  const trail: IndexCrumb[] = []
  if (workspace && index) {
    trail.push({ title: index.title, destination: "index" })
    if (location.view === "sources") trail.push({ title: "Sources", destination: activeDocument ? "upload" : undefined })
    if (activeDocument) trail.push({ title: activeDocument.title })
  }

  return { indexes, dossierIndexes, index, workspace, folders, documents, activeDocument, trail }
}

export function indexDestination(destination: IndexDestination, index: KnowledgeIndex): IndexLocation {
  if (destination === "workspace") return { view: "workspace", workspaceId: index.workspaceId }
  if (destination === "index") return { view: "index", key: indexKey(index) }
  return { view: "sources", key: indexKey(index) }
}
