import { useState } from "react"
import { IndexApp } from "../../src/index-app.tsx"
import type { IndexGateway } from "../../src/gateway.ts"
import { catalog, index, workspace } from "./index-data"

export interface UploadOptions {
  /** The second source read fails. */
  failRead: boolean
  overlapReads: boolean
}

export function uploadOptions(params: URLSearchParams): UploadOptions {
  return { failRead: params.has("failRead"), overlapReads: params.has("overlapReads") }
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
        if (primaryReads === 2 && options.overlapReads) {
          return new Promise<typeof snapshot>(resolve => { releaseEarlierRead = () => resolve(snapshot) })
        }
        if ((primaryReads === 2 && options.failRead) || (primaryReads === 3 && options.overlapReads)) {
          throw new Error("Sources unavailable")
        }
        return snapshot
      }
      if (operation === "dossiers") return { dossiers: [] }
      if (operation === "read") return { markdown: args.shortKey === otherIndex.shortKey ? "Foreign bytes" : "Source bytes" }
      if (operation === "upload") {
        uploadWrites++
        lastUploadId = String(args.uploadId)
        const saved = options.overlapReads
          ? { ...uploaded, id: "upload-" + uploadWrites, title: String(args.fileName), originalFileName: String(args.fileName) }
          : uploaded
        if (options.overlapReads) primaryDocuments.push(saved)
        return { receipt: { uploadId: args.uploadId, destination: { workspaceId: workspace.id, shortKey: index.shortKey },
          documentId: saved.id, folderId: primaryFolder.id, originalFileName: saved.originalFileName, size: 8 }, created: false }
      }
      throw new Error("Unexpected upload operation " + operation)
    },
    canMessage: true,
    async requestSummary() { summaryRequests++; throw new Error("Replay must not reserve a summary") },
    async openExternalLink() {},
  } as unknown as IndexGateway
  return {
    uploadGateway, operations: () => ({ writes: uploadWrites, summaries: summaryRequests, uploadId: lastUploadId, catalogReads, sourceReads }),
    releaseEarlierRead: () => releaseEarlierRead?.(),
  }
}

export function Upload({ options }: { options: UploadOptions }) {
  const [{ uploadGateway, operations, releaseEarlierRead }] = useState(() => createUploadFixture(options))
  return <><IndexApp gateway={uploadGateway} /><button onClick={() =>
    document.querySelector("output")!.textContent = JSON.stringify(operations())}>Inspect uploads</button>
    <output aria-label="Upload operations" />
    {options.overlapReads && <button onClick={releaseEarlierRead}>Release earlier source read</button>}</>
}
