import { useState } from "react"
import { indexHref } from "../../../src/features/index/routes"
import { IndexApp } from "../../../src/features/index/index-app.tsx"
import { createIndexGateway, type IndexGateway } from "../../../src/features/index/gateway.ts"
import type { IndexLocation } from "../../../src/features/index/index-navigation.ts"
import { catalog, index, workspace } from "./index-data"

export interface UploadOptions {
  /** The first source read after a write fails. */
  failRead: boolean
  replay: string | null
}

export function uploadOptions(params: URLSearchParams): UploadOptions {
  return { failRead: params.has("failRead"), replay: params.get("replay") }
}

const primaryFolder = { id: "primary", workspaceId: workspace.id, indexKey: index.shortKey, name: "Sources" }
const otherIndex = { ...index, shortKey: "OTHER", title: "Other index" }
const otherFolder = { id: "foreign", workspaceId: workspace.id, indexKey: otherIndex.shortKey, name: "Foreign sources" }
const uploaded = { id: "abcdefgh", folderId: primaryFolder.id, originalFileName: "Evidence.md", title: "Current title", description: "Edited summary" }
const foreign = { ...uploaded, folderId: otherFolder.id, title: "Foreign title", originalFileName: "Foreign.md" }
const uploadCatalog = { ...catalog, indexes: [index, otherIndex], folders: [primaryFolder, otherFolder], documents: [uploaded, foreign] }

// Counts what the Index app sends, so a test can tell a replayed upload from a new one.
function createUploadFixture(options: UploadOptions) {
  let failedReadback = false
  const requests: Record<string, unknown>[] = []
  let summaryRequests = 0
  let lastUploadId = ""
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
          structuredContent: { writeOutcome: "NotCommitted" } }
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
      if (operation === "catalog") return structuredClone(uploadCatalog)
      if (operation === "sources") {
        if (requests.length > 0 && options.failRead && !failedReadback) {
          failedReadback = true
          throw new Error("Catalog unavailable")
        }
        const folders = uploadCatalog.folders.filter(folder => folder.indexKey === args.shortKey)
        return { folders, documents: uploadCatalog.documents.filter(document => folders.some(folder => folder.id === document.folderId)) }
      }
      if (operation === "dossiers") return { dossiers: [] }
      if (operation === "read") return { markdown: args.shortKey === otherIndex.shortKey ? "Foreign bytes" : "Source bytes" }
      if (operation === "upload") return transport.call("upload", args)
      throw new Error("Unexpected upload operation " + operation)
    },
    canMessage: true,
    async requestSummary() { summaryRequests++; throw new Error("Replay must not reserve a summary") },
    async openExternalLink() {},
  } as unknown as IndexGateway
  return { uploadGateway, operations: () => ({ writes: requests.length, summaries: summaryRequests, uploadId: lastUploadId, requests }) }
}

export function Upload({ options }: { options: UploadOptions }) {
  const [{ uploadGateway, operations }] = useState(() => createUploadFixture(options))
  const [route, setRoute] = useState<IndexLocation>({ view: "home" })
  return <><IndexApp gateway={uploadGateway} workspaceId={workspace.id} chosen workspaceUnavailable={false}
    onDraftChange={() => {}} onWorkspaces={() => {}} onCreatedWorkspace={() => {}} route={route} hash={indexHref(route)} onRoute={setRoute} /><button type="button" onClick={() =>
    document.querySelector("output")!.textContent = JSON.stringify(operations())}>Inspect uploads</button>
    <output aria-label="Upload operations" /></>
}
