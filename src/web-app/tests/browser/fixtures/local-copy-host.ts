import type { Page } from "@playwright/test"
import type { DossierEntry } from "@epic/web-features/knowledge-index/dossier-model"
import type { IndexCatalog, IndexSources } from "@epic/web-features/knowledge-index/navigation"
import type { IndexComparison, IndexTransfer } from "../../../src/features/index/local-copy/local-copy"

/** An answer of a tool, or the message it refuses with, and what local Epic names in the metadata of a refusal of its own. */
type Answer<T> = T | { refused: string; member?: "connection" | "plan" | "operation" }

/** One place of the indexes: its catalog, and the same sources and dossiers for each of its indexes. */
interface Place {
  catalog: IndexCatalog
  sources?: IndexSources
  dossiers?: Answer<DossierEntry[]>
}

interface LocalCopyCase {
  host: Place
  /** The indexes on this PC. A fetch adds the index of the host to them, and a join its workspace. */
  pc: Place
  /** The answers of each tool in the order of the calls. The last one is given again. */
  comparisons?: Answer<IndexComparison>[]
  /** The answers to a comparison that names one dossier. */
  dossierComparisons?: Answer<IndexComparison>[]
  fetches?: Answer<IndexTransfer>[]
  publishes?: Answer<IndexTransfer>[]
  /** Tools whose answers wait for `releaseAnswers`. Each call is recorded when it arrives. */
  held?: string[]
  /** Tools whose calls fail in transit: the call is recorded and carried out, and its answer never comes. */
  lost?: string[]
}

interface ToolCall { tool: string; args: Record<string, unknown> }

/**
 * Stands for the two places of a connected installation and for the tools of a local copy. It records every Index call
 * and every launch of a workspace with its arguments. A place keeps the indexes, the folders and the documents that are
 * written to it. Every other call goes on to the test host.
 */
export async function answerLocalCopy(page: Page, config: LocalCopyCase) {
  await page.addInitScript(({ host, pc, comparisons = [], dossierComparisons = [], fetches = [], publishes = [], held = [], lost = [] }) => {
    if (window !== window.top) return
    const calls: ToolCall[] = []
    Object.assign(window, { localCopyCalls: calls })
    const released = new Promise<void>(resolve => window.addEventListener("release-answers", () => resolve(), { once: true }))
    const next = <T>(answers: T[]): T | undefined => answers.length > 1 ? answers.shift() : answers[0]

    function answerOf(tool: string, args: Record<string, unknown>): unknown {
      const place = args.storage === "local" ? pc : host
      const scope = { workspaceId: String(args.workspaceId), shortKey: String(args.shortKey) }
      const written = () => { place.sources ??= { folders: [], documents: [] }; return place.sources }
      switch (tool) {
        case "index_catalog": return place.catalog
        case "index_sources": return place.sources ?? { folders: [], documents: [] }
        case "index_dossier_list": {
          const dossiers = place.dossiers ?? []
          return Array.isArray(dossiers) ? { dossiers } : dossiers
        }
        case "index_create": {
          const index = { ...scope, title: String(args.title), description: String(args.description) }
          place.catalog.indexes.push(index)
          return index
        }
        case "index_folder_create": {
          const folder = { id: "folder-" + String(args.name), workspaceId: scope.workspaceId, indexKey: scope.shortKey, name: String(args.name) }
          written().folders.push(folder)
          return folder
        }
        case "index_upload": {
          const originalFileName = String(args.fileName)
          const document = { id: "7k3m9q2d", folderId: String(args.folderId), title: originalFileName.slice(0, -3), description: "", originalFileName }
          written().documents.push(document)
          return { created: true, receipt: { uploadId: args.uploadId, destination: scope, documentId: document.id, folderId: document.folderId,
            originalFileName, size: atob(String(args.contentBase64)).length } }
        }
        case "index_document_read": return { markdown: "Uploaded evidence" }
        case "index_local_copy_compare": return next(typeof args.dossierId === "string" ? dossierComparisons : comparisons)
        case "index_local_copy_fetch": {
          const index = host.catalog.indexes.find(item => item.workspaceId === args.workspaceId && item.shortKey === args.shortKey)
          if (index && !pc.catalog.indexes.some(item => item.workspaceId === index.workspaceId && item.shortKey === index.shortKey)) pc.catalog.indexes.push(index)
          return next(fetches)
        }
        case "index_local_copy_publish": return next(publishes)
        case "workspace_launch": {
          const workspace = { id: String(args.draftId), code: "JOINED", name: String(args.name) }
          pc.catalog.workspaces.push(workspace)
          return { ...workspace, repositories: [] }
        }
      }
    }

    window.addEventListener("message", event => {
      const request = event.data as { jsonrpc?: string; id?: number; method?: string; params?: { name?: string; arguments?: Record<string, unknown> } }
      const tool = request?.params?.name
      if (request?.jsonrpc !== "2.0" || request.method !== "tools/call" || !tool || (!tool.startsWith("index_") && tool !== "workspace_launch")) return
      const args = request.params?.arguments ?? {}
      const reply = (message: object) => (event.source as Window).postMessage({ jsonrpc: "2.0", id: request.id, ...message }, { targetOrigin: location.origin })
      // A held call is carried out when its answer goes, so a page that reads meanwhile sees the places as they were.
      const waits = held.includes(tool)
      const answer = waits ? {} : answerOf(tool, args) as object | undefined
      if (!answer) return
      calls.push({ tool, args })
      event.stopImmediatePropagation()
      if (waits) void released.then(() => reply({ result: resultOf(answerOf(tool, args) as object) }))
      else if (lost.includes(tool)) reply({ error: { code: -32603, message: "The answer was lost." } })
      else reply({ result: resultOf(answer) })
    }, true)

    function resultOf(answer: object) {
      const failure = "refused" in answer && { code: "MOD103", failure: "Validation", message: answer.refused, ...("member" in answer ? { member: answer.member } : {}) }
      return failure ? { isError: true, _meta: { "epic/failure": failure }, content: [{ type: "text", text: failure.message }] }
        : { content: [], structuredContent: answer }
    }
  }, config)
  return async (tool: string) => (await page.evaluate(() => (window as unknown as { localCopyCalls: ToolCall[] }).localCopyCalls))
    .filter(call => call.tool === tool).map(call => call.args)
}

/** Lets the answers go that a case held with `held`. */
export function releaseAnswers(page: Page) {
  return page.evaluate(() => { window.dispatchEvent(new Event("release-answers")) })
}
