export type Workspace = { id: string; name: string; code: string }
export type KnowledgeIndex = { workspaceId: string; shortKey: string; title: string; description: string }
export type IndexFolder = { id: string; workspaceId: string; indexKey: string; name: string }
export type IndexDocument = { id: string; folderId: string; title: string; description: string; originalFileName: string }
export type IndexScope = Pick<KnowledgeIndex, "workspaceId" | "shortKey">
export type IndexCatalog = { workspaces: Workspace[]; indexes: KnowledgeIndex[] }
export type IndexSources = { folders: IndexFolder[]; documents: IndexDocument[] }

export type IndexLocation =
  | { view: "home"; preferredWorkspaceId?: string }
  | { view: "workspace"; workspaceId: string }
  | { view: "unavailable"; workspaceId: string }
  | { view: "index"; key: string }
  | { view: "sources"; key: string; documentId?: string }

/** Index detail hashes keep their owner so an old link cannot open a different index. */
export type IndexRoute = { workspaceId?: string; shortKey?: string; sources?: boolean; documentId?: string }

export type IndexDestination = "workspace" | "index" | "upload"
type IndexCrumb = { title: string; destination?: IndexDestination }

export function indexKey(index: IndexScope) {
  return index.workspaceId + "/" + index.shortKey
}

function parseIndexKey(key: string) {
  const separator = key.indexOf("/")
  return { workspaceId: key.slice(0, separator), shortKey: key.slice(separator + 1) }
}

export function indexLocation(route: IndexRoute, workspaceId: string | undefined): IndexLocation {
  if (!workspaceId) return { view: "home" }
  if (!route.shortKey) return { view: "workspace", workspaceId }
  if (route.workspaceId !== workspaceId) return { view: "unavailable", workspaceId }
  const key = indexKey({ workspaceId, shortKey: route.shortKey })
  if (!route.sources) return { view: "index", key }
  return route.documentId ? { view: "sources", key, documentId: route.documentId } : { view: "sources", key }
}

/** The route of a location, or undefined for an index that the scoped workspace does not own. */
export function indexRoute(location: IndexLocation, workspaceId: string | undefined): IndexRoute | undefined {
  if (location.view === "home" || location.view === "workspace") return {}
  if (location.view === "unavailable") return undefined
  const { workspaceId: owner, shortKey } = parseIndexKey(location.key)
  if (owner !== workspaceId || !shortKey) return undefined
  if (location.view === "index") return { workspaceId: owner, shortKey }
  return { workspaceId: owner, shortKey, sources: true, ...(location.documentId && { documentId: location.documentId }) }
}

const emptySources: IndexSources = { folders: [], documents: [] }

export function indexDocuments(sources: IndexSources | undefined, index: IndexScope) {
  if (!sources) return emptySources
  const folders = sources.folders.filter((item) => item.workspaceId === index.workspaceId && item.indexKey === index.shortKey)
  const folderIds = new Set(folders.map((folder) => folder.id))
  return { folders, documents: sources.documents.filter((item) => folderIds.has(item.folderId)) }
}

export function indexView(catalog: IndexCatalog | undefined, location: IndexLocation) {
  const index = location.view === "sources" || location.view === "index"
    ? catalog?.indexes.find((item) => indexKey(item) === location.key) : undefined
  const workspaceId = location.view === "home" ? location.preferredWorkspaceId
    : location.view === "workspace" || location.view === "unavailable" ? location.workspaceId : parseIndexKey(location.key).workspaceId
  const requestedWorkspace = workspaceId ? catalog?.workspaces.find((item) => item.id === workspaceId) : undefined
  // Only the dashboard falls back to another workspace. A routed key keeps the workspace it belongs to.
  const workspace = requestedWorkspace ?? (location.view === "home" ? catalog?.workspaces[0] : undefined)
  const missing = catalog !== undefined && (location.view === "unavailable" || ((location.view === "index" || location.view === "sources") && !index))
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
  if (destination === "workspace") return { view: "workspace", workspaceId: index.workspaceId }
  if (destination === "index") return { view: "index", key: indexKey(index) }
  return { view: "sources", key: indexKey(index) }
}
