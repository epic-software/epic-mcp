import assert from "node:assert/strict"
import { test } from "node:test"
import { indexDestination, indexDocuments, indexKey, indexView, type IndexCatalog } from "../src/index-navigation.ts"

const research = { workspaceId: "team", shortKey: "research", title: "Research", description: "" }
const operations = { ...research, shortKey: "operations", title: "Operations" }
const otherResearch = { ...research, workspaceId: "other", title: "Other research" }
const reports = { id: "reports", workspaceId: "team", indexKey: "research", name: "Reports" }
const otherReports = { ...reports, id: "other-reports", workspaceId: "other" }
const document = { id: "first", folderId: "reports", title: "First report", description: "", originalFileName: "first.md" }
const otherDocument = { ...document, id: "second", folderId: "other-reports" }
const catalog: IndexCatalog = {
  workspaces: [
    { id: "team", code: "team", name: "Team" },
    { id: "other", code: "other", name: "Other" },
    { id: "empty", code: "empty", name: "Empty" },
  ],
  indexes: [research, operations, otherResearch],
  folders: [reports, otherReports],
  documents: [document, otherDocument],
}

test("the dashboard lists every index in the selected workspace", () => {
  const initial = indexView(catalog, { view: "home" })
  assert.equal(initial.workspace?.id, "team")
  assert.deepEqual(initial.indexes, [research, operations])
  assert.deepEqual(initial.dossierIndexes, [research, operations])
  assert.equal(initial.index, undefined)
  assert.equal(initial.activeDocument, undefined)
})

test("workspace selection includes every owned index and allows workspaces with no indexes", () => {
  const other = indexView(catalog, { view: "workspace", workspaceId: "other" })
  assert.deepEqual(other.indexes, [otherResearch])
  const empty = indexView(catalog, { view: "workspace", workspaceId: "empty" })
  assert.equal(empty.workspace?.id, "empty")
  assert.deepEqual(empty.indexes, [])
  assert.deepEqual(empty.dossierIndexes, [])
})

test("selecting an index scopes its dossiers while retaining the owning workspace's index menu", () => {
  const selected = indexView(catalog, indexDestination("index", research))
  assert.equal(selected.workspace?.id, "team")
  assert.equal(selected.index, research)
  assert.deepEqual(selected.dossierIndexes, [research])
  assert.deepEqual(selected.indexes, [research, operations])

  const other = indexView(catalog, indexDestination("index", otherResearch))
  assert.equal(other.workspace?.id, "other")
  assert.deepEqual(other.dossierIndexes, [otherResearch])
  assert.deepEqual(other.indexes, [otherResearch])
  assert.equal(other.activeDocument, undefined)
})

test("a project link chooses the landing workspace while explicit navigation can open another", () => {
  const linked = { ...catalog, projectWorkspaceId: "other" }
  assert.equal(indexView(linked, { view: "home" }).workspace?.id, "other")
  assert.equal(indexView(linked, { view: "workspace", workspaceId: "team" }).workspace?.id, "team")
  assert.equal(indexView({ ...linked, projectWorkspaceId: "removed" }, { view: "home" }).workspace?.id, "team")
})

test("sources and editor attachments resolve within the owning index even when short keys match", () => {
  assert.deepEqual(indexDocuments(catalog, research), { folders: [reports], documents: [document] })
  assert.deepEqual(indexDocuments(catalog, otherResearch), { folders: [otherReports], documents: [otherDocument] })
  const wrongDocument = indexView(catalog, { view: "sources", key: indexKey(research), documentId: otherDocument.id })
  assert.equal(wrongDocument.activeDocument, undefined)
})

test("source breadcrumbs return to the owning index or its upload view", () => {
  const reader = indexView(catalog, { view: "sources", key: indexKey(research), documentId: document.id })
  assert.equal(reader.activeDocument, document)
  assert.equal(reader.index, research)
  assert.deepEqual(reader.trail, [
    { title: "Research", destination: "index" },
    { title: "Sources", destination: "upload" },
    { title: "First report" },
  ])
  const upload = indexView(catalog, indexDestination("upload", research))
  assert.equal(upload.index, research)
  assert.equal(upload.activeDocument, undefined)
  const workspace = indexView(catalog, indexDestination("workspace", research))
  assert.equal(workspace.index, undefined)
  assert.deepEqual(workspace.indexes, [research, operations])
  assert.deepEqual(workspace.dossierIndexes, [research, operations])
})
