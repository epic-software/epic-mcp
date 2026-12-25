import type { Page } from "@playwright/test"
import type { DossierDraft, DossierEntry, DossierRead } from "@epic/web-features/knowledge-index/dossier-model"

export type StorageCatalog = {
  workspaces: { id: string; code: string; name: string }[]
  indexes: { workspaceId: string; shortKey: string; title: string; description: string }[]
  dossiers?: DossierEntry[]
}

/** One Index call as the test host received it. A call that names no storage has the storage "own". */
export type StorageCall = { tool: string; storage: string; workspaceId?: string; shortKey?: string }

/** A dossier save as the test host received it. */
type StorageSave = { storage: string; workspaceId: string; shortKey: string; title: string }

type StorageLog = { calls: StorageCall[]; saves: StorageSave[] }

/**
 * Stands for the two storages of a connected installation, and records every Index call with the storage it named.
 * The local storage has the workspace Research with the index "Own notes". It lists no dossier until one is saved,
 * keeps the saved one for later reads, and has no folders. With a catalog for the host, the catalog and the sources
 * of the host are answered from it. A supplied dossier list makes that operation available on the host. Otherwise
 * the call goes on to the test host, which refuses what the storage on the host does not offer.
 */
export async function answerStorages(page: Page, host?: StorageCatalog) {
  await page.addInitScript(hostCatalog => {
    if (window !== window.top) return
    const log: StorageLog = { calls: [], saves: [] }
    Object.assign(window, { storageLog: log })
    const local: StorageCatalog = {
      workspaces: [{ id: "workspace-1", code: "RSH", name: "Research" }],
      indexes: [{ workspaceId: "workspace-1", shortKey: "notes", title: "Own notes", description: "" }],
    }
    let saved: DossierRead | undefined
    window.addEventListener("message", event => {
      const request = event.data as { jsonrpc?: string; id?: number; method?: string; params?: { name?: string; arguments?: Record<string, unknown> } }
      const name = request?.params?.name
      if (request?.jsonrpc !== "2.0" || request.method !== "tools/call" || !name?.startsWith("index_")) return
      const args = request.params?.arguments ?? {}
      const storage = typeof args.storage === "string" ? args.storage : "own"
      const named = (key: string) => typeof args[key] === "string" ? { [key]: args[key] } : {}
      log.calls.push({ tool: name, storage, ...named("workspaceId"), ...named("shortKey") })
      const answer = (structuredContent: unknown) => {
        event.stopImmediatePropagation()
        ;(event.source as Window).postMessage({ jsonrpc: "2.0", id: request.id, result: { content: [], structuredContent } }, { targetOrigin: location.origin })
      }
      if (storage !== "local") {
        if (!hostCatalog) return
        if (name === "index_catalog") answer(hostCatalog)
        else if (name === "index_sources") answer({ folders: [], documents: [] })
        else if (name === "index_dossier_list" && hostCatalog.dossiers) answer({ dossiers: hostCatalog.dossiers })
        return
      }
      if (name === "index_catalog") answer(local)
      else if (name === "index_sources") answer({ folders: [], documents: [] })
      else if (name === "index_dossier_list") answer({ dossiers: saved ? [saved.dossier] : [] })
      else if (name === "index_dossier_save") {
        const draft = args.draft as DossierDraft
        const dossier = { id: draft.dossierId, revisionId: draft.revisionId, title: draft.title, description: draft.description }
        saved = { dossier, executiveSummary: draft.executiveSummary,
          mainPage: { ...draft.mainPage, revisionId: draft.revisionId, statements: [] }, subpages: [], sources: [] }
        log.saves.push({ storage, workspaceId: String(args.workspaceId), shortKey: String(args.shortKey), title: draft.title })
        answer(dossier)
      } else if (name === "index_dossier_read" && saved && args.dossierId === saved.dossier.id) answer(saved)
    }, true)
  }, host)
  const read = () => page.evaluate(() => (window as unknown as { storageLog: StorageLog }).storageLog)
  return {
    calls: async () => (await read()).calls,
    saves: async () => (await read()).saves,
  }
}
