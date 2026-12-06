import assert from "node:assert/strict"
import { test } from "node:test"
import { routeView } from "@epic/web-ui/router"
import { indexDestination, indexDocuments, indexKey, indexLocation, indexRoute, indexView, type IndexCatalog, type IndexLocation } from "../src/features/index/index-navigation.ts"
import { indexHref, indexPages } from "../src/features/index/routes.ts"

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

test("the dashboard waits for a workspace choice", () => {
  const initial = indexView(catalog, { view: "home" })
  assert.equal(initial.workspace, undefined)
  assert.deepEqual(initial.indexes, [])
  assert.deepEqual(initial.dossierIndexes, [])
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

test("an empty catalog has no workspace or index to select", () => {
  const empty = indexView({ workspaces: [], indexes: [], folders: [], documents: [] }, { view: "home" })
  assert.equal(empty.workspace, undefined)
  assert.equal(empty.index, undefined)
  assert.deepEqual(empty.indexes, [])
  assert.deepEqual(empty.dossierIndexes, [])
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

test("Index locations of the scoped workspace round-trip through the Index routes", () => {
  const locations: IndexLocation[] = [
    { view: "workspace", workspaceId: "team" },
    { view: "index", key: indexKey(research) },
    { view: "sources", key: indexKey(research) },
    { view: "sources", key: indexKey(research), documentId: "a/b" },
  ]
  const pages = indexPages(() => null)
  const matchIndexRoute = (hash: string) => pages.find(page => page.resolve(hash))?.resolve(hash)?.location
  for (const location of locations) {
    const route = indexRoute(location, "team")
    assert.ok(route, location.view)
    const hash = indexHref(route)
    assert.equal(routeView(hash), "index", hash)
    assert.deepEqual(matchIndexRoute(hash), route, hash)
    assert.deepEqual(indexLocation(route, "team"), location, hash)
  }
  assert.deepEqual(indexRoute({ view: "home" }, "team"), {})
  assert.equal(indexRoute(indexDestination("index", otherResearch), "team"), undefined)
  assert.deepEqual(indexLocation({ shortKey: "research" }, undefined), { view: "home" })
  assert.equal(matchIndexRoute("#/index/research"), undefined)
  assert.equal(matchIndexRoute("#/designer/research"), undefined)
})

test("a routed key the selected workspace does not own keeps that workspace and opens no index", () => {
  const sameKey = indexLocation({ workspaceId: "team", shortKey: otherResearch.shortKey }, "other")
  assert.equal(indexView(catalog, sameKey).index, undefined)
  assert.equal(indexView(catalog, sameKey).missing, true)
  for (const view of ["index", "sources"] as const) {
    const unknown = indexView(catalog, { view, key: indexKey({ workspaceId: "other", shortKey: operations.shortKey }) })
    assert.equal(unknown.workspace?.id, "other", view)
    assert.equal(unknown.index, undefined)
    assert.equal(unknown.missing, true)
    assert.deepEqual(unknown.indexes, [otherResearch])
    assert.deepEqual(unknown.dossierIndexes, [])
    assert.deepEqual(unknown.trail, [])
  }
  assert.equal(indexView(catalog, indexDestination("index", otherResearch)).missing, false)
  assert.equal(indexView(undefined, { view: "index", key: indexKey(otherResearch) }).missing, false)
})
