import assert from "node:assert/strict"
import { test } from "node:test"
import { indexDestination, indexKey, indexView, parseIndexTrail, type IndexCatalog } from "../src/lib/index-navigation.ts"

const research = { workspaceId: "team", shortKey: "research", title: "Research", description: "" }
const reports = { id: "reports", workspaceId: "team", indexKey: "research", name: "Reports" }
const document = { id: "first", folderId: "reports", title: "First report", description: "", originalFileName: "first.md" }
const catalog: IndexCatalog = {
  workspaces: [{ id: "team", code: "team", name: "Team" }, { id: "other", code: "other", name: "Other" }],
  indexes: [research],
  folders: [reports],
  documents: [document],
}

test("opening a populated index selects its upload view before a document is selected", () => {
  const initial = indexView(catalog, { view: "home" })
  assert.equal(initial.index, research)
  assert.equal(initial.activeDocument, undefined)
  assert.deepEqual(initial.trail.map((crumb) => crumb.title), ["Index", "Team", "Research"])
  assert.equal(initial.trail.at(-1)?.destination, undefined)
})

test("the index breadcrumb returns from a document to uploads and the workspace breadcrumb scopes the index picker", () => {
  const other = { ...research, workspaceId: "other", title: "Other research" }
  const fullCatalog = { ...catalog, indexes: [research, other] }
  const reader = indexView(fullCatalog, { view: "index", key: indexKey(research), documentId: document.id })
  assert.equal(reader.activeDocument, document)
  assert.deepEqual(reader.trail, [
    { title: "Index", destination: "home" },
    { title: "Team", destination: "workspace" },
    { title: "Research", destination: "upload" },
    { title: "First report" },
  ])
  const upload = indexDestination(reader.trail[2].destination, reader.index)!
  assert.equal(indexView(fullCatalog, upload).activeDocument, undefined)
  const team = indexDestination(reader.trail[1].destination, reader.index)!
  const workspace = indexView(fullCatalog, team)
  assert.equal(workspace.index, undefined)
  assert.deepEqual(workspace.indexes, [research])
  const home = indexDestination(workspace.trail[0].destination, workspace.index)!
  assert.deepEqual(indexView(fullCatalog, home).indexes, [research, other])
})

test("the Index bridge accepts only known breadcrumb destinations", () => {
  const trail = parseIndexTrail([{ title: "Index", destination: "home" }, { title: "Research" }])
  assert.equal(trail?.[0].destination, "home")
  assert.equal(trail?.[1].title, "Research")
  assert.equal(parseIndexTrail([{ title: "Index", destination: "#review" }]), undefined)
  assert.equal(parseIndexTrail([null]), undefined)
})
