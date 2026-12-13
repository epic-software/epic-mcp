import type { ModelContextPart, OpenItem } from "@epic/web-ui/model-context"
import type { DossierEntry } from "./dossier-model.ts"
import type { IndexDocument, IndexLocation, KnowledgeIndex, NamedStorage, Workspace } from "./index-navigation.ts"

// The identifiers carry the argument names of the Index tools: workspaceId, shortKey, documentId, dossierId, storage.
// A page whose calls name a storage passes it on, so the model reaches the index the person sees and not one of the
// same key in the other storage. In a connected installation every page names one, and a write needs it.
const named = (storage?: NamedStorage) => storage ? { storage } : {}

function indexItem(index: KnowledgeIndex, storage?: NamedStorage): OpenItem {
  return { kind: "index", title: index.title, ids: { workspaceId: index.workspaceId, shortKey: index.shortKey, ...named(storage) } }
}

// What the Index page has open: the workspace, the index and the document being read. Never the document text.
export function indexPageContext({ location, workspace, index, document, storage }: {
  location: IndexLocation
  workspace?: Pick<Workspace, "id" | "name">
  index?: KnowledgeIndex
  document?: Pick<IndexDocument, "id" | "title">
  storage?: NamedStorage
}): ModelContextPart {
  const view = location.view === "sources" ? document ? "Document" : "Sources"
    : location.view === "index" ? "Index dossiers" : "Dashboard"
  return {
    view: storage === "local" ? "Local " + view.toLowerCase() : view,
    items: [
      ...(workspace ? [{ kind: "workspace", title: workspace.name, ids: { workspaceId: workspace.id } }] : []),
      ...(index ? [indexItem(index, storage)] : []),
      ...(index && document ? [{ kind: "document", title: document.title, ids: { documentId: document.id, ...named(storage) } }] : []),
    ],
  }
}

// What the dossier panel has open. A dossier names its own index, because the dashboard lists dossiers of several.
// A draft that was never saved has no dossier on the server yet, so it names only the index it will belong to.
export function dossierContext(opened: {
  index: KnowledgeIndex
  dossier?: Pick<DossierEntry, "id" | "revisionId" | "title">
  editing?: boolean
} | undefined, storage?: NamedStorage): ModelContextPart | undefined {
  if (!opened) return undefined
  const { index, dossier, editing } = opened
  if (!dossier) return { view: "New dossier", items: [indexItem(index, storage)] }
  return {
    view: editing ? "Dossier editor" : "Dossier",
    items: [{
      kind: "dossier",
      title: dossier.title,
      ids: { workspaceId: index.workspaceId, shortKey: index.shortKey, dossierId: dossier.id, revisionId: dossier.revisionId, ...named(storage) },
    }],
  }
}
