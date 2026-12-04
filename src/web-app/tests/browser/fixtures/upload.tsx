import { useState } from "react"
import { IndexApp } from "@epic/index-ui/index-app.tsx"
import type { IndexGateway } from "@epic/index-ui/gateway.ts"
import { catalog, index, workspace } from "./index-data"

export interface UploadOptions {
  /** The second catalog read fails. */
  failRead: boolean
}

export function uploadOptions(params: URLSearchParams): UploadOptions {
  return { failRead: params.has("failRead") }
}

const primaryFolder = { id: "primary", workspaceId: workspace.id, indexKey: index.shortKey, name: "Sources" }
const otherIndex = { ...index, shortKey: "OTHER", title: "Other index" }
const otherFolder = { id: "foreign", workspaceId: workspace.id, indexKey: otherIndex.shortKey, name: "Foreign sources" }
const uploaded = { id: "abcdefgh", folderId: primaryFolder.id, originalFileName: "Evidence.md", title: "Current title", description: "Edited summary" }
const foreign = { ...uploaded, folderId: otherFolder.id, title: "Foreign title", originalFileName: "Foreign.md" }
const uploadCatalog = { ...catalog, indexes: [index, otherIndex], folders: [primaryFolder, otherFolder], documents: [uploaded, foreign] }

// Counts what the Index app sends, so a test can tell a replayed upload from a new one.
function createUploadFixture(options: UploadOptions) {
  let catalogReads = 0
  let uploadWrites = 0
  let summaryRequests = 0
  let lastUploadId = ""
  const uploadGateway = {
    async call(operation: string, args: Record<string, unknown> = {}) {
      if (operation === "catalog") {
        if (++catalogReads === 2 && options.failRead) throw new Error("Catalog unavailable")
        return structuredClone(uploadCatalog)
      }
      if (operation === "dossiers") return { dossiers: [] }
      if (operation === "read") return { markdown: args.shortKey === otherIndex.shortKey ? "Foreign bytes" : "Source bytes" }
      if (operation === "upload") {
        uploadWrites++
        lastUploadId = String(args.uploadId)
        return { receipt: { uploadId: args.uploadId, destination: { workspaceId: workspace.id, shortKey: index.shortKey },
          documentId: uploaded.id, folderId: primaryFolder.id, originalFileName: uploaded.originalFileName, size: 8 }, created: false }
      }
      throw new Error("Unexpected upload operation " + operation)
    },
    canMessage: true,
    async requestSummary() { summaryRequests++; throw new Error("Replay must not reserve a summary") },
    async openExternalLink() {},
  } as unknown as IndexGateway
  return { uploadGateway, operations: () => ({ writes: uploadWrites, summaries: summaryRequests, uploadId: lastUploadId }) }
}

export function Upload({ options }: { options: UploadOptions }) {
  const [{ uploadGateway, operations }] = useState(() => createUploadFixture(options))
  return <><IndexApp gateway={uploadGateway} /><button onClick={() =>
    document.querySelector("output")!.textContent = JSON.stringify(operations())}>Inspect uploads</button>
    <output aria-label="Upload operations" /></>
}
