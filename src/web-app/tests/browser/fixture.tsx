import { useState } from "react"
import { createRoot } from "react-dom/client"
import { ThemeProvider } from "@epic/web-ui/components/theme-provider"
import { IndexApp } from "@epic/index-ui/index-app.tsx"
import { IndexDiagramRenderer, IndexMarkdown } from "@epic/index-ui/index-markdown.tsx"
import { MarkdownTextarea } from "@epic/index-ui/markdown-textarea.tsx"
import { DossierPanel } from "@epic/index-ui/dossier-panel.tsx"
import { DossierEditor } from "@epic/index-ui/dossier-editor.tsx"
import { newDossier, type DossierDraft, type DossierRead } from "@epic/index-ui/dossier-model.ts"
import type { IndexGateway } from "@epic/index-ui/gateway.ts"
import { useReviewFindings } from "../../src/hooks/use-review-findings"
import type { ReviewGateway } from "../../src/lib/review-gateway"
import type { FindingDetail, FlagDecisionReceipt, ReviewSnapshot } from "../../src/lib/review-contracts"

function Markdown() {
  const [value, setValue] = useState("A\r\n\nB")
  return <><MarkdownTextarea aria-label="Markdown" value={value} onValueChange={setValue} />
    <output aria-label="Raw Markdown">{JSON.stringify(value)}</output></>
}

const workspace = { id: "workspace", name: "Workspace", code: "WS" }
const index = { workspaceId: workspace.id, shortKey: "KB", title: "Knowledge", description: "" }
const indexes = [index]
const catalog = { workspaces: [workspace], indexes, folders: [], documents: [] }
const navigation = { current: workspace, workspaces: [workspace], onSelect() {} }
const emptyDraft = newDossier()
let draft: DossierDraft = { ...emptyDraft, title: "Design", executiveSummary: "Summary",
  mainPage: { ...emptyDraft.mainPage, title: "Overview", markdown: "Body" } }
let failRead = false
const saves: (string | null)[] = []
const entry = () => ({ id: draft.dossierId, revisionId: draft.revisionId, title: draft.title, description: draft.description })
const dossierGateway = {
  async call(operation: string, args: Record<string, unknown> = {}) {
    if (operation === "dossiers") return { dossiers: [entry()] }
    if (operation === "dossierEdit") return { ...draft, expectedRevisionId: draft.revisionId }
    if (operation === "dossierSave") {
      const next = args.draft as DossierDraft
      if (next.expectedRevisionId !== draft.revisionId) throw new Error("Stale revision")
      saves.push(next.expectedRevisionId)
      draft = next
      failRead = saves.length === 1
      return entry()
    }
    if (operation === "dossier") {
      if (failRead) { failRead = false; throw new Error("Read unavailable") }
      return { dossier: entry(), executiveSummary: draft.executiveSummary,
        mainPage: { ...draft.mainPage, revisionId: draft.revisionId, statements: [] }, subpages: [], sources: [] } satisfies DossierRead
    }
    throw new Error("Unexpected operation " + operation)
  },
  canMessage: false, requestSummary: async () => {}, openLink: async () => {},
} as unknown as IndexGateway

function Dossier() {
  return <><DossierPanel sidebar={null} workspace={workspace} workspaceNavigation={navigation}
    activeIndex={index} indexes={indexes} catalog={catalog} gateway={dossierGateway}
    onHome={() => {}} onIndex={() => {}} onSources={() => {}} refreshCatalog={async () => {}} />
    <button onClick={() => document.querySelector("output")!.textContent = JSON.stringify(saves)}>Inspect saves</button>
    <output aria-label="Saved baselines" /></>
}

function CallbackFailure() {
  return <DossierEditor initial={draft} documents={[]} onSave={async () => entry()}
    onSaved={() => { throw new Error("Presentation unavailable") }} onCancel={() => {}} />
}

function deferred<T>() {
  let resolve!: (value: T) => void
  const promise = new Promise<T>(yes => { resolve = yes })
  return { promise, resolve }
}
const revision = { id: "revision", repositoryKey: "REPO", title: "Concern", description: "Consequence", severity: "High" as const, reporter: null }
const flag = { id: "flag", displayId: "FLG-1", scope: { repositoryId: "repository", repositoryName: "Repository", pullRequest: null },
  revision, status: "Raised" as const, raisedBy: { name: "Raiser", raisedAt: "2026-11-12T10:00:00Z", flagDisplayId: "FLG-1" }, decision: null }
const finding = { id: "finding", displayId: "FND-1", scope: flag.scope, revision, initialRevisionId: revision.id,
  sourceFlagId: null, raisedBy: null, createdAt: "2026-11-12T11:00:00Z", updatedAt: "2026-11-12T11:00:00Z" }
const receipt: FlagDecisionReceipt = { flagId: flag.id, verdict: "Dismissed", findingId: null, decidedBy: "Reviewer", decidedAt: "2026-11-12T11:00:00Z" }
const decision = deferred<FlagDecisionReceipt>()
const detail = deferred<FindingDetail>()
const reviews: ReviewGateway = {
  postFindingComment: async () => { throw new Error("Unexpected comment publication") },
  readFindingIssueTarget: async () => { throw new Error("Unexpected issue target read") },
  openFindingIssue: async () => { throw new Error("Unexpected issue") },
  readReviewOverview: async (): Promise<ReviewSnapshot> => ({ findings: { items: [], nextCursor: 1 }, flags: { items: [flag], nextCursor: null } }),
  decideFlag: () => decision.promise,
  readFindingDetail: () => detail.promise,
  readFlagDetail: async () => { throw new Error("Unexpected Flag read") },
}
const evidence = { ...revision,
  evidence: { reporter: null, claimAssessment: null, codeExcerpts: null, chainOfEvents: null, reproduction: null, citations: null },
  presentation: { primaryCodeExcerptId: null, claimRationale: null, likelihood: null } }
function Reviews() {
  const [selected, select] = useState<string | null>(null)
  const feed = useReviewFindings(reviews, true, selected)
  return <><button onClick={() => void feed.decideFlag("flag", "Dismissed", "revision")}>Decide Flag</button>
    <button onClick={() => select("finding")}>Open Finding</button>
    <button onClick={() => decision.resolve(receipt)}>Commit decision</button>
    <button onClick={() => detail.resolve({ summary: finding, initialRevision: evidence, currentRevision: evidence })}>Deliver Finding</button>
    <output aria-label="Review loading">{String(feed.loading)}</output>
    <output aria-label="Review error">{String(feed.loadError)}</output>
    <output aria-label="Finding title">{feed.model.contentRevisions.find(row => row.id === "revision")?.title ?? ""}</output></>
}
const primaryFolder = { id: "primary", workspaceId: workspace.id, indexKey: index.shortKey, name: "Sources" }
const otherIndex = { ...index, shortKey: "OTHER", title: "Other index" }
const otherFolder = { id: "foreign", workspaceId: workspace.id, indexKey: otherIndex.shortKey, name: "Foreign sources" }
const uploaded = { id: "abcdefgh", folderId: primaryFolder.id, originalFileName: "Evidence.md", title: "Current title", description: "Edited summary" }
const foreign = { ...uploaded, folderId: otherFolder.id, title: "Foreign title", originalFileName: "Foreign.md" }
const uploadCatalog = { ...catalog, indexes: [index, otherIndex], folders: [primaryFolder, otherFolder], documents: [uploaded, foreign] }
let catalogReads = 0
let uploadWrites = 0
let summaryRequests = 0
let lastUploadId = ""
const uploadGateway = {
  async call(operation: string, args: Record<string, unknown> = {}) {
    if (operation === "catalog") {
      if (++catalogReads === 2 && new URLSearchParams(location.search).has("failRead")) throw new Error("Catalog unavailable")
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
function Upload() {
  return <><IndexApp gateway={uploadGateway} /><button onClick={() =>
    document.querySelector("output")!.textContent = JSON.stringify({ writes: uploadWrites, summaries: summaryRequests, uploadId: lastUploadId })}>Inspect uploads</button>
    <output aria-label="Upload operations" /></>
}
// The renderer has accounted for a thick stroke outside the drawing's unstroked bounds.
const thickOutline = '<svg xmlns="http://www.w3.org/2000/svg" viewBox="-20 -20 140 140"><g><rect width="100" height="100" fill="none" stroke="black" stroke-width="15"/></g></svg>'
const renderThickOutline = async () => thickOutline
function IndexDiagram() {
  const markdown = ["```mermaid", "flowchart TD; A[Outline]", "```"].join("\n")
  return <IndexDiagramRenderer.Provider value={renderThickOutline}>
    <IndexMarkdown markdown={markdown} emptyMessage="" />
  </IndexDiagramRenderer.Provider>
}

const mode = new URLSearchParams(location.search).get("mode")
createRoot(document.getElementById("root")!).render(<ThemeProvider>{mode === "dossier" ? <Dossier /> : mode === "callback" ? <CallbackFailure /> : mode === "reviews" ? <Reviews /> : mode === "upload" ? <Upload /> : mode === "index-diagram" ? <IndexDiagram /> : <Markdown />}</ThemeProvider>)
