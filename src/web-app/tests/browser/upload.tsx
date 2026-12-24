import { useState } from "react"
import { createScope } from "@epic/web-ui/scope"
import { KnowledgeIndexes } from "@epic/web-features/knowledge-index"
import type { IndexGateway } from "@epic/web-features/knowledge-index/gateway"
import { mcpIndexGateway } from "../../src/features/index/gateway.ts"
import type { IndexLocation } from "@epic/web-features/knowledge-index/navigation"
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
  const sourceReads: object[] = []
  let uploadWrites = 0
  let summaryRequests = 0
  let lastUploadId = ""
  let releaseEarlierRead: (() => void) | undefined
  const primaryDocuments = [uploaded]
  const requests: object[] = []
  const transport = mcpIndexGateway({
    getHostCapabilities: () => ({}),
    async sendMessage() { throw new Error("Unexpected message") },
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
  const unexpected = async () => { throw new Error("Unexpected Index operation") }
  const uploadGateway: IndexGateway = {
    maximumUploadBytes: transport.maximumUploadBytes,
    async catalog() {
      catalogReads++
      return structuredClone(uploadCatalog)
    },
    async sources(request) {
      sourceReads.push(request)
      if (request.workspaceId !== workspace.id) throw new Error("Missing source workspace")
      if (request.shortKey === otherIndex.shortKey) return { folders: [otherFolder], documents: [foreign] }
      if (request.shortKey !== index.shortKey) throw new Error("Missing source index")
      primaryReads++
      const snapshot = structuredClone({ folders: [primaryFolder], documents: primaryDocuments })
      if (primaryReads === 3 && options.overlapReads) {
        return new Promise<typeof snapshot>(resolve => { releaseEarlierRead = () => resolve(snapshot) })
      }
      if ((primaryReads === 2 && (options.failRead || options.overlapReads)) || (primaryReads === 4 && options.overlapReads)) {
        throw new Error("Sources unavailable")
      }
      return snapshot
    },
    dossiers: async () => ({ dossiers: [] }),
    document: async ({ shortKey }) => ({ markdown: shortKey === otherIndex.shortKey ? "Foreign bytes" : "Source bytes" }),
    async upload(request) {
      uploadWrites++
      if (options.replay) return transport.upload(request)
      requests.push(structuredClone(request))
      lastUploadId = request.uploadId
      const saved = options.overlapReads
        ? { ...uploaded, id: "upload-" + uploadWrites, title: request.fileName, originalFileName: request.fileName }
        : uploaded
      if (options.overlapReads) primaryDocuments.push(saved)
      return { receipt: { uploadId: request.uploadId, destination: { workspaceId: workspace.id, shortKey: index.shortKey },
        documentId: saved.id, folderId: primaryFolder.id, originalFileName: saved.originalFileName, size: atob(request.contentBase64).length }, created: false }
    },
    createIndex: unexpected,
    createFolder: unexpected,
    dossier: unexpected,
    dossierPage: unexpected,
    dossierSource: unexpected,
    dossierActivity: unexpected,
    dossierEditing: { draft: unexpected, save: unexpected, uploadSource: unexpected },
    summaries: {
      async request() { summaryRequests++; throw new Error("Replay must not reserve a summary") },
      status: unexpected,
    },
  }
  return {
    uploadGateway, operations: () => ({ writes: uploadWrites, summaries: summaryRequests, uploadId: lastUploadId, catalogReads, sourceReads, requests }),
    releaseEarlierRead: () => releaseEarlierRead?.(),
  }
}

export function Upload({ options }: { options: UploadOptions }) {
  const [{ uploadGateway, operations, releaseEarlierRead }] = useState(() => createUploadFixture(options))
  const [route, setRoute] = useState<IndexLocation>({ view: "home" })
  const [workspaceScope] = useState(createScope)
  return <><KnowledgeIndexes gateway={uploadGateway} workspace={{ requestedWorkspaceId: workspace.id, preferredOwner: workspace.id, fixedOwner: true }}
    workspaceScope={workspaceScope} location={route} navigation={{ open: setRoute }} /><button type="button" onClick={() =>
    document.querySelector("output")!.textContent = JSON.stringify(operations())}>Inspect uploads</button>
    <output aria-label="Upload operations" />
    {options.overlapReads && <button type="button" onClick={releaseEarlierRead}>Release earlier source read</button>}</>
}
