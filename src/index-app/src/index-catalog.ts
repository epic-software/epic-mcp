import { indexKey, type IndexCatalog, type IndexDocument, type KnowledgeIndex } from "./index-navigation.ts"
import type { UploadResult } from "./upload-attempt.ts"

type PendingUpload = { index: KnowledgeIndex; result: UploadResult; suggestTitle: boolean }
type RecoveredUpload = PendingUpload & { document: IndexDocument }
type CatalogSnapshot = { catalog?: IndexCatalog; pendingUploads: readonly PendingUpload[] }

export function createIndexCatalog(read: (signal?: AbortSignal) => Promise<IndexCatalog>) {
  let snapshot: CatalogSnapshot = { pendingUploads: [] }
  let generation = 0
  const listeners = new Set<() => void>()

  function publish(next: CatalogSnapshot) {
    snapshot = next
    for (const listener of listeners) listener()
  }

  function invalidate() {
    generation++
  }

  function update(change: (catalog: IndexCatalog) => IndexCatalog) {
    invalidate()
    if (snapshot.catalog) publish({ ...snapshot, catalog: change(snapshot.catalog) })
  }

  function rememberUpload(pending: PendingUpload) {
    invalidate()
    // A replay must keep the original receipt's eligibility for a summary.
    if (snapshot.pendingUploads.some(upload => indexKey(upload.index) === indexKey(pending.index)
      && upload.result.receipt.uploadId === pending.result.receipt.uploadId)) return
    publish({ ...snapshot, pendingUploads: [...snapshot.pendingUploads, pending] })
  }

  async function refresh(signal?: AbortSignal): Promise<RecoveredUpload[] | undefined> {
    const requested = ++generation
    const current = () => requested === generation && !signal?.aborted
    let catalog: IndexCatalog
    try {
      catalog = await read(signal)
    } catch (error) {
      if (!current()) return
      throw error
    }
    // A read started before a newer read or a confirmed write cannot replace the catalog.
    if (!current()) return

    const pendingUploads: PendingUpload[] = []
    const recovered: RecoveredUpload[] = []
    for (const upload of snapshot.pendingUploads) {
      const { receipt } = upload.result
      const folder = catalog.folders.find(item => item.id === receipt.folderId
        && item.workspaceId === receipt.destination.workspaceId && item.indexKey === receipt.destination.shortKey)
      const document = folder && catalog.documents.find(item => item.id === receipt.documentId && item.folderId === folder.id)
      if (document) recovered.push({ ...upload, document })
      else pendingUploads.push(upload)
    }
    publish({ catalog, pendingUploads })
    return recovered
  }

  return {
    refresh, invalidate, update, rememberUpload,
    getSnapshot: () => snapshot,
    subscribe(listener: () => void) {
      listeners.add(listener)
      return () => { listeners.delete(listener) }
    },
  }
}
