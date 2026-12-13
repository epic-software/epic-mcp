import { useState } from "react"
import { indexHref } from "../../src/features/index/routes"
import { IndexApp } from "../../src/features/index/index-app.tsx"
import { createIndexGateway, type IndexGateway, type IndexRequests } from "../../src/features/index/gateway.ts"
import type { IndexLocation } from "../../src/features/index/index-navigation.ts"
import { catalog, index, workspace } from "./index-data"

export interface UploadOptions {
  /** The second source read fails. */
  failRead: boolean
  overlapReads: boolean
  replay?: string | null
}

export function uploadOptions(params: URLSearchParams): UploadOptions {
  return { failRead: params.has("failRead"), overlapReads: params.has("overlapReads"), replay: params.get("replay") }
}

const primaryFolder = { id: "primary", workspaceId: workspace.id, indexKey: index.shortKey, name: "Sources" }
const otherIndex = { ...index, shortKey: "OTHER", title: "Other index" }
const otherFolder = { id: "foreign", workspaceId: workspace.id, indexKey: otherIndex.shortKey, name: "Foreign sources" }
const uploaded = { id: "abcdefgh", folderId: primaryFolder.id, originalFileName: "Evidence.md", title: "Current title", description: "Edited summary" }
const foreign = { ...uploaded, folderId: otherFolder.id, title: "Foreign title", originalFileName: "Foreign.md" }
const uploadCatalog = { ...catalog, indexes: [index, otherIndex] }

// Counts what the Index app sends, so a test can tell a replayed upload from a new one.
function createUploadFixture(options: UploadOptions) {
  let catalogReads = 0
  let primaryReads = 0
  const sourceReads: Record<string, unknown>[] = []
  let uploadWrites = 0
  let summaryRequests = 0
  let lastUploadId = ""
  let releaseEarlierRead: (() => void) | undefined
  const primaryDocuments = [uploaded]
  const requests: Record<string, unknown>[] = []
  const transport = createIndexGateway({
    getHostCapabilities: () => ({}),
    async sendMessage() { throw new Error("Unexpected message") },
    async openLink() { throw new Error("Unexpected navigation") },
    async callServerTool({ arguments: args = {} }) {
      requests.push(structuredClone(args))
      lastUploadId = String(args.uploadId)
      if (options.replay && requests.length === 1) throw new Error("Upload reply was lost.")
      if (options.replay === "conflict" && requests.length === 2)
        return { isError: true, content: [{ type: "text", text: "A document with that filename already exists in this folder." }],
          _meta: { "epic/writeOutcome": "NotCommitted" } }
      const size = atob(String(args.contentBase64)).length
      return { content: [], structuredContent: { receipt: {
        uploadId: args.uploadId, destination: { workspaceId: workspace.id, shortKey: index.shortKey },
        documentId: uploaded.id, folderId: primaryFolder.id, originalFileName: args.fileName,
        size: options.replay === "size" && requests.length === 2 ? size + 1 : size,
      }, created: false } }
    },
  })
  const uploadGateway = {
    async call(operation: string, args: Record<string, unknown> = {}) {
      if (operation === "catalog") {
        catalogReads++
        return structuredClone(uploadCatalog)
      }
      if (operation === "sources") {
        sourceReads.push(args)
        if (args.workspaceId !== workspace.id) throw new Error("Missing source workspace")
        if (args.shortKey === otherIndex.shortKey) return { folders: [otherFolder], documents: [foreign] }
        if (args.shortKey !== index.shortKey) throw new Error("Missing source index")
        primaryReads++
        const snapshot = structuredClone({ folders: [primaryFolder], documents: primaryDocuments })
        if (primaryReads === 3 && options.overlapReads) {
          return new Promise<typeof snapshot>(resolve => { releaseEarlierRead = () => resolve(snapshot) })
        }
        if ((primaryReads === 2 && (options.failRead || options.overlapReads)) || (primaryReads === 4 && options.overlapReads)) {
          throw new Error("Sources unavailable")
        }
        return snapshot
      }
      if (operation === "dossiers") return { dossiers: [] }
      if (operation === "read") return { markdown: args.shortKey === otherIndex.shortKey ? "Foreign bytes" : "Source bytes" }
      if (operation === "upload") {
        uploadWrites++
        if (options.replay) return transport.call("upload", args as IndexRequests["upload"])
        requests.push(structuredClone(args))
        lastUploadId = String(args.uploadId)
        const saved = options.overlapReads
          ? { ...uploaded, id: "upload-" + uploadWrites, title: String(args.fileName), originalFileName: String(args.fileName) }
          : uploaded
        if (options.overlapReads) primaryDocuments.push(saved)
        return { receipt: { uploadId: args.uploadId, destination: { workspaceId: workspace.id, shortKey: index.shortKey },
          documentId: saved.id, folderId: primaryFolder.id, originalFileName: saved.originalFileName, size: atob(String(args.contentBase64)).length }, created: false }
      }
      throw new Error("Unexpected upload operation " + operation)
    },
    canSummarize: true,
    hasDossiers: true,
    async requestSummary() { summaryRequests++; throw new Error("Replay must not reserve a summary") },
    async openExternalLink() {},
  } as unknown as IndexGateway
  return {
    uploadGateway, operations: () => ({ writes: uploadWrites, summaries: summaryRequests, uploadId: lastUploadId, catalogReads, sourceReads, requests }),
    releaseEarlierRead: () => releaseEarlierRead?.(),
  }
}

export function Upload({ options }: { options: UploadOptions }) {
  const [{ uploadGateway, operations, releaseEarlierRead }] = useState(() => createUploadFixture(options))
  const [route, setRoute] = useState<IndexLocation>({ view: "home" })
  return <><IndexApp gateway={uploadGateway} requestedWorkspaceId={workspace.id} discoverWorkspace={false}
    preferredOwner={workspace.id} fixedOwner workspaceUnavailable={false}
    onDraftChange={() => {}} onWorkspaces={() => {}} onCreatedWorkspace={() => {}} route={route} hash={indexHref(route)} onRoute={setRoute} /><button type="button" onClick={() =>
    document.querySelector("output")!.textContent = JSON.stringify(operations())}>Inspect uploads</button>
    <output aria-label="Upload operations" />
    {options.overlapReads && <button type="button" onClick={releaseEarlierRead}>Release earlier source read</button>}</>
}
