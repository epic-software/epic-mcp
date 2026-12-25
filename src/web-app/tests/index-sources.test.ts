import assert from "node:assert/strict"
import { test } from "node:test"
import { createIndexSources } from "../../web-features/knowledge-index/index-sources.ts"
import type { IndexScope, IndexSources, IndexDocument } from "@epic/web-features/knowledge-index/navigation"

const workspace = { id: "workspace", name: "Workspace", code: "WS" }
const index = { workspaceId: workspace.id, shortKey: "KB", title: "Knowledge", description: "" }
const folder = { id: "sources", workspaceId: workspace.id, indexKey: index.shortKey, name: "Sources" }
const sources: IndexSources = { folders: [folder], documents: [] }

function document(id: string): IndexDocument {
  return { id, folderId: folder.id, title: id, originalFileName: id + ".md", description: "" }
}

function pendingUpload(id: string, created = true) {
  return { suggestTitle: false, result: { created, receipt: {
    uploadId: id, destination: { workspaceId: workspace.id, shortKey: index.shortKey },
    documentId: id, folderId: folder.id, originalFileName: id + ".md", size: 2,
  } } }
}

function controlledSources() {
  const requests: { scope: IndexScope; resolve: (value: IndexSources) => void; reject: (error: Error) => void }[] = []
  const store = createIndexSources(scope => new Promise<IndexSources>((resolve, reject) => requests.push({ scope, resolve, reject })))
  return { store, requests }
}

test("a late read cannot replace a newer source list or consume its uploads", async () => {
  const { store, requests } = controlledSources()
  const first = pendingUpload("first")
  const second = pendingUpload("second")
  store.rememberUpload(first)
  const older = store.refresh(index)
  store.rememberUpload(second)
  const newer = store.refresh(index)

  const current = { ...sources, documents: [document("second")] }
  requests[1].resolve(current)
  assert.deepEqual(await newer, [{ ...second, document: current.documents[0] }])

  requests[0].resolve({ ...sources, documents: [document("first")] })
  assert.equal(await older, undefined)
  assert.deepEqual(store.getSnapshot().byIndex.get("workspace/KB"), current)
  assert.deepEqual(store.getSnapshot().pendingUploads, [first])
})

test("a read in flight cannot overwrite a confirmed source change", async () => {
  const { store, requests } = controlledSources()
  const initial = store.refresh(index)
  requests[0].resolve(sources)
  await initial

  const stale = store.refresh(index)
  const saved = { ...folder, id: "saved" }
  store.update(index, current => ({ ...current, folders: [...current.folders, saved] }))
  requests[1].resolve(sources)
  assert.equal(await stale, undefined)
  assert.deepEqual(store.getSnapshot().byIndex.get("workspace/KB")?.folders, [folder, saved])
})

test("upload recovery retains the original receipt through a replay, failed read, and wrong scope", async () => {
  const { store, requests } = controlledSources()
  const pending = pendingUpload("first")
  store.rememberUpload(pending)
  store.rememberUpload(pendingUpload("first", false))
  const failed = store.refresh(index)
  requests[0].reject(new Error("Sources unavailable"))
  await assert.rejects(failed, /Sources unavailable/)
  assert.equal(store.getSnapshot().errors.get("workspace/KB"), "Sources unavailable")

  const wrong = store.refresh(index)
  const saved = document("first")
  requests[1].resolve({ ...sources, folders: [{ ...folder, workspaceId: "other" }], documents: [saved] })
  assert.deepEqual(await wrong, [])
  assert.equal(store.getSnapshot().errors.has("workspace/KB"), false)
  assert.deepEqual(store.getSnapshot().pendingUploads, [pending])

  const readback = store.refresh(index)
  requests[2].resolve({ ...sources, documents: [saved] })
  assert.deepEqual(await readback, [{ ...pending, document: saved }])
  assert.deepEqual(store.getSnapshot().pendingUploads, [])
})

test("a read in another index preserves the current source response and upload receipt", async () => {
  const { store, requests } = controlledSources()
  const pending = pendingUpload("first")
  const other = { ...index, workspaceId: "other" }
  store.rememberUpload(pending)
  const first = store.refresh(index)
  const second = store.refresh(other)
  assert.deepEqual(requests.map(request => request.scope), [index, other])

  requests[1].resolve(sources)
  assert.deepEqual(await second, [])
  assert.deepEqual(store.getSnapshot().pendingUploads, [pending])

  const saved = document("first")
  requests[0].resolve({ ...sources, documents: [saved] })
  assert.deepEqual(await first, [{ ...pending, document: saved }])
  assert.deepEqual(store.getSnapshot().pendingUploads, [])
  assert.equal(store.getSnapshot().byIndex.size, 2)
})

test("a folder acknowledgement updates the entry already seen by a refresh", async () => {
  const { store, requests } = controlledSources()
  const pending = store.refresh(index)
  requests[0].resolve(sources)
  await pending
  const saved = { ...folder, name: "Confirmed folder" }
  store.rememberFolder(index, saved)
  assert.deepEqual(store.getSnapshot().byIndex.get("workspace/KB")?.folders, [saved])
})
