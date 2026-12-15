import { indexKey, type IndexDocument, type IndexFolder, type IndexScope, type IndexSources } from "./index-navigation.ts"
import type { UploadResult } from "./upload-attempt.ts"

type PendingUpload = { result: UploadResult; suggestTitle: boolean }
type RecoveredUpload = PendingUpload & { document: IndexDocument }
type SourceSnapshot = {
  byIndex: ReadonlyMap<string, IndexSources>
  pendingUploads: readonly PendingUpload[]
  errors: ReadonlyMap<string, string>
}

export function createIndexSources(read: (index: IndexScope, signal?: AbortSignal) => Promise<IndexSources>) {
  let snapshot: SourceSnapshot = { byIndex: new Map(), pendingUploads: [], errors: new Map() }
  const generations = new Map<string, number>()
  const reading = new Map<string, number>()
  const listeners = new Set<() => void>()

  function publish(next: SourceSnapshot) {
    snapshot = next
    for (const listener of listeners) listener()
  }

  function advance(key: string) {
    const generation = (generations.get(key) ?? 0) + 1
    generations.set(key, generation)
    return generation
  }

  function update(index: IndexScope, change: (sources: IndexSources) => IndexSources) {
    const key = indexKey(index)
    advance(key)
    const sources = snapshot.byIndex.get(key)
    if (sources) publish({ ...snapshot, byIndex: new Map(snapshot.byIndex).set(key, change(sources)) })
  }

  function rememberFolder(index: IndexScope, folder: IndexFolder) {
    update(index, current => ({
      ...current,
      folders: [...new Map([...current.folders, folder].map(item => [item.id, item])).values()],
    }))
  }

  function rememberUpload(pending: PendingUpload) {
    const key = indexKey(pending.result.receipt.destination)
    advance(key)
    // Keep the original creation receipt when a replay arrives before readback.
    if (snapshot.pendingUploads.some(({ result: { receipt } }) =>
      indexKey(receipt.destination) === key && receipt.uploadId === pending.result.receipt.uploadId)) return
    publish({ ...snapshot, pendingUploads: [...snapshot.pendingUploads, pending] })
  }

  /**
   * A `quiet` refresh is a background re-read. It starts only when no read of the index is in flight and supersedes
   * none, a failure keeps what is shown, and its answer is shown only while `latest` says that no other read started after it.
   */
  async function refresh(index: IndexScope, signal?: AbortSignal,
    { quiet = false, latest = () => true }: { quiet?: boolean; latest?: () => boolean } = {}): Promise<RecoveredUpload[] | undefined> {
    const key = indexKey(index)
    if (quiet && reading.get(key)) return
    const requested = quiet ? generations.get(key) ?? 0 : advance(key)
    const current = () => requested === (generations.get(key) ?? 0) && !signal?.aborted && latest()
    let sources: IndexSources
    reading.set(key, (reading.get(key) ?? 0) + 1)
    try {
      sources = await read(index, signal)
    } catch (error) {
      if (quiet || !current()) return
      const message = error instanceof Error ? error.message : "Could not load Index sources."
      publish({ ...snapshot, errors: new Map(snapshot.errors).set(key, message) })
      throw error
    } finally {
      reading.set(key, (reading.get(key) ?? 1) - 1)
    }
    // A write or newer read supersedes only work for the same index.
    if (!current()) return

    const pendingUploads: PendingUpload[] = []
    const recovered: RecoveredUpload[] = []
    for (const upload of snapshot.pendingUploads) {
      const { receipt } = upload.result
      const folder = key === indexKey(receipt.destination) && sources.folders.find(item => item.id === receipt.folderId
        && item.workspaceId === receipt.destination.workspaceId && item.indexKey === receipt.destination.shortKey)
      const document = folder && sources.documents.find(item => item.id === receipt.documentId && item.folderId === folder.id)
      if (document) recovered.push({ ...upload, document })
      else pendingUploads.push(upload)
    }
    const errors = new Map(snapshot.errors)
    errors.delete(key)
    publish({ byIndex: new Map(snapshot.byIndex).set(key, sources), pendingUploads, errors })
    return recovered
  }

  return {
    refresh, update, rememberFolder, rememberUpload,
    getSnapshot: () => snapshot,
    subscribe(listener: () => void) {
      listeners.add(listener)
      return () => { listeners.delete(listener) }
    },
  }
}
