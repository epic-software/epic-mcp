import assert from "node:assert/strict"
import { test } from "node:test"
import { routeView } from "@epic/web-ui/router"
import { indexDestination, indexDocuments, indexView, sourceView, type IndexCatalog, type IndexLocation } from "../src/features/index/index-navigation.ts"
import { connectedIndexPages, indexHref, indexPages, indexStorage } from "../src/features/index/routes.ts"
import { pageNavigation, resolvePage, type EpicView } from "../src/shell/routes.ts"

// The Index view as the registry composes it: what a connected installation adds comes first, so its addresses resolve first.
function composedIndexView(connected: boolean): EpicView {
  return { id: "index", title: "Index", home: "#/index", features: [
    { view: "index", requires: "connectedIndex", enabled: connected, pages: connectedIndexPages(() => null) },
    { view: "index", title: "Index", home: "#/index", enabled: true, pages: indexPages(() => null) },
  ] }
}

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
}
const sources = {
  folders: [reports, otherReports],
  documents: [document, otherDocument],
}

test("the dashboard waits for a workspace choice", () => {
  const initial = indexView(catalog, { view: "home" })
  assert.equal(initial.workspace, undefined)
  assert.deepEqual(initial.indexes, [])
  assert.deepEqual(initial.dossierIndexes, [])
  assert.equal(initial.index, undefined)
})

test("workspace selection includes every owned index and allows workspaces with no indexes", () => {
  const other = indexView(catalog, { view: "home" }, "other")
  assert.deepEqual(other.indexes, [otherResearch])
  const empty = indexView(catalog, { view: "home" }, "empty")
  assert.equal(empty.workspace?.id, "empty")
  assert.deepEqual(empty.indexes, [])
  assert.deepEqual(empty.dossierIndexes, [])
})

test("selecting an index scopes its dossiers while retaining the owning workspace's index menu", () => {
  const selected = indexView(catalog, indexDestination("index", research), research.workspaceId)
  assert.equal(selected.workspace?.id, "team")
  assert.equal(selected.index, research)
  assert.deepEqual(selected.dossierIndexes, [research])
  assert.deepEqual(selected.indexes, [research, operations])

  const other = indexView(catalog, indexDestination("index", otherResearch), otherResearch.workspaceId)
  assert.equal(other.workspace?.id, "other")
  assert.deepEqual(other.dossierIndexes, [otherResearch])
  assert.deepEqual(other.indexes, [otherResearch])
})

test("an empty catalog has no workspace or index to select", () => {
  const empty = indexView({ workspaces: [], indexes: [] }, { view: "home" })
  assert.equal(empty.workspace, undefined)
  assert.equal(empty.index, undefined)
  assert.deepEqual(empty.indexes, [])
  assert.deepEqual(empty.dossierIndexes, [])
})

test("sources and editor attachments resolve within the owning index even when short keys match", () => {
  assert.deepEqual(indexDocuments(sources, research), { folders: [reports], documents: [document] })
  assert.deepEqual(indexDocuments(sources, otherResearch), { folders: [otherReports], documents: [otherDocument] })
  const wrongDocument = sourceView(research, { view: "sources", workspaceId: research.workspaceId, shortKey: research.shortKey, documentId: otherDocument.id }, sources)
  assert.equal(wrongDocument.activeDocument, undefined)
})

test("source breadcrumbs return to the owning index or its upload view", () => {
  const reader = sourceView(research, { view: "sources", workspaceId: research.workspaceId, shortKey: research.shortKey, documentId: document.id }, sources)
  assert.equal(reader.activeDocument, document)
  assert.deepEqual(reader.trail, [
    { title: "Research", destination: "index" },
    { title: "Sources", destination: "upload" },
    { title: "First report" },
  ])
  const upload = sourceView(research, indexDestination("upload", research), sources)
  assert.equal(upload.activeDocument, undefined)
  const workspace = indexView(catalog, indexDestination("workspace", research), research.workspaceId)
  assert.equal(workspace.index, undefined)
  assert.deepEqual(workspace.indexes, [research, operations])
  assert.deepEqual(workspace.dossierIndexes, [research, operations])
})

test("Index locations of the scoped workspace round-trip through the Index routes", () => {
  const samples = ["#/index", "#/index/team/research", "#/index/team/research/sources", "#/index/team/research/sources/a%2Fb"]
  const pages = indexPages(() => null)
  assert.equal(samples.length, pages.length)
  const matchIndexRoute = (hash: string) => pages.find(page => page.resolve(hash))?.resolve(hash)?.location as IndexLocation | undefined
  for (const hash of samples) {
    const location = matchIndexRoute(hash)
    assert.ok(location, hash)
    assert.equal(routeView(hash), "index", hash)
    assert.equal(indexHref(location), hash)
  }
  assert.equal(matchIndexRoute("#/index/research"), undefined)
  assert.equal(matchIndexRoute("#/designer/research"), undefined)
})

test("Index locations of the local storage round-trip through the local routes and name their storage", () => {
  const samples = ["#/index/local", "#/index/local/team/research", "#/index/local/team/research/sources", "#/index/local/team/research/sources/a%2Fb"]
  const pages = connectedIndexPages(() => null)
  // One entry for the indexes on the host, which serves no address, and the four local pages.
  assert.equal(pages.length, samples.length + 1)
  for (const hash of samples) {
    const location = pages.find(page => page.resolve(hash))?.resolve(hash)?.location as IndexLocation | undefined
    assert.ok(location, hash)
    assert.equal(routeView(hash), "index", hash)
    assert.equal(indexStorage(hash), "local", hash)
    assert.equal(indexHref(location, "local"), hash)
    assert.equal(indexStorage(indexHref(location)), undefined, hash)
  }
  // A workspace or an index whose name starts with the word is not the local storage.
  assert.equal(indexStorage("#/index/locality/research"), undefined)
  assert.equal(indexStorage("#/index"), undefined)
})

test("a connected installation shows a Connected and a Local entry, and only the page that is open is active", () => {
  const connected = composedIndexView(true)
  const standalone = composedIndexView(false)
  const entries = (hash: string) => pageNavigation(connected, hash).map(entry => [entry.label, entry.href, entry.active])

  assert.deepEqual(pageNavigation(standalone, "#/index"), [])
  assert.deepEqual(entries("#/index"), [["Connected indexes", "#/index", true], ["Local indexes", "#/index/local", false]])
  assert.deepEqual(entries("#/index/team/research/sources"), [["Connected indexes", "#/index", true], ["Local indexes", "#/index/local", false]])
  assert.deepEqual(entries("#/index/local"), [["Connected indexes", "#/index", false], ["Local indexes", "#/index/local", true]])
  assert.deepEqual(entries("#/index/local/team/research"), [["Connected indexes", "#/index", false], ["Local indexes", "#/index/local", true]])
})

test("an address of the local storage opens a local page, also for an index whose key reads like a route", () => {
  const connected = composedIndexView(true)
  const standalone = composedIndexView(false)
  const opened = (hash: string) => {
    const resolved = resolvePage(connected, hash)
    return resolved && { location: resolved.location, requires: resolved.feature.requires, enabled: resolved.feature.enabled }
  }

  assert.deepEqual(opened("#/index"), { location: { view: "home" }, requires: undefined, enabled: true })
  assert.deepEqual(opened("#/index/local"), { location: { view: "home" }, requires: "connectedIndex", enabled: true })
  // The index "sources" of workspace "team" in the local storage, not the sources of an index "team" in a workspace "local".
  assert.deepEqual(opened("#/index/local/team/sources"),
    { location: { view: "index", workspaceId: "team", shortKey: "sources" }, requires: "connectedIndex", enabled: true })
  assert.deepEqual(opened("#/index/team/research"),
    { location: { view: "index", workspaceId: "team", shortKey: "research" }, requires: undefined, enabled: true })
  // An installation without a host has no local page apart from its own pages, and says what is missing.
  assert.equal(resolvePage(standalone, "#/index/local")?.feature.enabled, false)
  assert.equal(resolvePage(standalone, "#/index")?.feature.enabled, true)
})

test("a routed key the selected workspace does not own keeps that workspace and opens no index", () => {
  const sameKey = indexDestination("index", research)
  assert.equal(indexView(catalog, sameKey, "other").index, undefined)
  assert.equal(indexView(catalog, sameKey, "other").missing, true)
  for (const view of ["index", "sources"] as const) {
    const unknown = indexView(catalog, { view, workspaceId: "other", shortKey: operations.shortKey }, "other")
    assert.equal(unknown.workspace?.id, "other", view)
    assert.equal(unknown.index, undefined)
    assert.equal(unknown.missing, true)
    assert.deepEqual(unknown.indexes, [otherResearch])
    assert.deepEqual(unknown.dossierIndexes, [])
    assert.deepEqual(sourceView(unknown.index, { view, workspaceId: otherResearch.workspaceId, shortKey: otherResearch.shortKey }, sources).trail, [])
  }
  assert.equal(indexView(catalog, indexDestination("index", otherResearch), otherResearch.workspaceId).missing, false)
  assert.equal(indexView(undefined, indexDestination("index", otherResearch), otherResearch.workspaceId).missing, false)
})
