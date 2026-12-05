import assert from "node:assert/strict"
import { test } from "node:test"
import { createIndexCatalog } from "../src/index-catalog.ts"
import type { IndexCatalog, IndexDocument } from "../src/index-navigation.ts"

const workspace = { id: "workspace", name: "Workspace", code: "WS" }
const index = { workspaceId: workspace.id, shortKey: "KB", title: "Knowledge", description: "" }
const folder = { id: "sources", workspaceId: workspace.id, indexKey: index.shortKey, name: "Sources" }
const catalog: IndexCatalog = { workspaces: [workspace], indexes: [index], folders: [folder], documents: [] }

function document(id: string): IndexDocument {
  return { id, folderId: folder.id, title: id, originalFileName: id + ".md", description: "" }
}

function pendingUpload(id: string, created = true) {
  return { index, suggestTitle: false, result: { created, receipt: {
    uploadId: id, destination: { workspaceId: workspace.id, shortKey: index.shortKey },
    documentId: id, folderId: folder.id, originalFileName: id + ".md", size: 2,
  } } }
}

function controlledCatalog() {
  const requests: { resolve: (value: IndexCatalog) => void; reject: (error: Error) => void }[] = []
  const store = createIndexCatalog(() => new Promise<IndexCatalog>((resolve, reject) => requests.push({ resolve, reject })))
  return { store, requests }
}

test("a late read cannot replace a newer catalog or consume its uploads", async () => {
  const { store, requests } = controlledCatalog()
  const first = pendingUpload("first")
  const second = pendingUpload("second")
  store.rememberUpload(first)
  const older = store.refresh()
  store.rememberUpload(second)
  const newer = store.refresh()

  const current = { ...catalog, documents: [document("second")] }
  requests[1].resolve(current)
  assert.deepEqual(await newer, [{ ...second, document: current.documents[0] }])

  requests[0].resolve({ ...catalog, documents: [document("first")] })
  assert.equal(await older, undefined)
  assert.deepEqual(store.getSnapshot(), { catalog: current, pendingUploads: [first] })
})

test("a read in flight cannot overwrite a confirmed catalog change", async () => {
  const { store, requests } = controlledCatalog()
  const initial = store.refresh()
  requests[0].resolve(catalog)
  await initial

  const stale = store.refresh()
  const saved = { ...folder, id: "saved" }
  store.update(current => ({ ...current, folders: [...current.folders, saved] }))
  requests[1].resolve(catalog)
  assert.equal(await stale, undefined)
  assert.deepEqual(store.getSnapshot().catalog?.folders, [folder, saved])
})

test("upload recovery retains the original receipt through a replay, failed read, and wrong scope", async () => {
  const { store, requests } = controlledCatalog()
  const pending = pendingUpload("first")
  store.rememberUpload(pending)
  store.rememberUpload(pendingUpload("first", false))
  const failed = store.refresh()
  requests[0].reject(new Error("Catalog unavailable"))
  await assert.rejects(failed, /Catalog unavailable/)

  const wrong = store.refresh()
  const saved = document("first")
  requests[1].resolve({ ...catalog, folders: [{ ...folder, workspaceId: "other" }], documents: [saved] })
  assert.deepEqual(await wrong, [])
  assert.deepEqual(store.getSnapshot().pendingUploads, [pending])

  const readback = store.refresh()
  requests[2].resolve({ ...catalog, documents: [saved] })
  assert.deepEqual(await readback, [{ ...pending, document: saved }])
  assert.deepEqual(store.getSnapshot().pendingUploads, [])
})
