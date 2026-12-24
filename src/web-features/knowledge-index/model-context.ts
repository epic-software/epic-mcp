import type { ModelContextPart, OpenItem } from "@epic/web-ui/model-context"
import type { DossierEntry } from "./dossier-model.ts"
import type { IndexDocument, IndexLocation, KnowledgeIndex, Workspace } from "./navigation.ts"

// The identifiers carry the argument names of the Index operations: workspaceId, shortKey, documentId and dossierId. A
// shell whose operations take more of them, such as the storage they speak of, adds those where it reports the part.
function indexItem(index: KnowledgeIndex): OpenItem {
  return { kind: "index", title: index.title, ids: { workspaceId: index.workspaceId, shortKey: index.shortKey } }
}

// What the Index page has open: the workspace, the index and the document being read. Never the document text.
export function indexPageContext({ location, workspace, index, document }: {
  location: IndexLocation
  workspace?: Pick<Workspace, "id" | "name">
  index?: KnowledgeIndex
  document?: Pick<IndexDocument, "id" | "title">
}): ModelContextPart {
  return {
    view: location.view === "sources" ? document ? "Document" : "Sources"
      : location.view === "index" ? "Index dossiers" : "Dashboard",
    items: [
      ...(workspace ? [{ kind: "workspace", title: workspace.name, ids: { workspaceId: workspace.id } }] : []),
      ...(index ? [indexItem(index)] : []),
      ...(index && document ? [{ kind: "document", title: document.title, ids: { documentId: document.id } }] : []),
    ],
  }
}

// What the dossier panel has open. A dossier names its own index, because the dashboard lists dossiers of several.
// A draft that was never saved has no dossier on the server yet, so it names only the index it will belong to.
export function dossierContext(opened: {
  index: KnowledgeIndex
  dossier?: Pick<DossierEntry, "id" | "revisionId" | "title">
  editing?: boolean
} | undefined): ModelContextPart | undefined {
  if (!opened) return undefined
  const { index, dossier, editing } = opened
  if (!dossier) return { view: "New dossier", items: [indexItem(index)] }
  return {
    view: editing ? "Dossier editor" : "Dossier",
    items: [{
      kind: "dossier",
      title: dossier.title,
      ids: { workspaceId: index.workspaceId, shortKey: index.shortKey, dossierId: dossier.id, revisionId: dossier.revisionId },
    }],
  }
}
