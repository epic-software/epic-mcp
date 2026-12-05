import { useState } from "react"
import { DossierEditor } from "../../src/dossier-editor.tsx"
import { DossierUpload, type DossierUploadDraft } from "../../src/dossier-upload.tsx"
import { DossierPanel } from "../../src/dossier-panel.tsx"
import { newDossier, type DossierDraft, type DossierRead } from "../../src/dossier-model.ts"
import { DossierUploadRejected, type IndexGateway } from "../../src/gateway.ts"
import { index, indexes, workspace } from "./index-data"

const navigation = { current: workspace, workspaces: [workspace], onSelect() {} }
const emptyDraft = newDossier()
export const initialDraft: DossierDraft = { ...emptyDraft, title: "Design", executiveSummary: "Summary",
  mainPage: { ...emptyDraft.mainPage, title: "Overview", markdown: "Body" } }
export const dossierEntry = (draft: DossierDraft) => ({ id: draft.dossierId, revisionId: draft.revisionId, title: draft.title, description: draft.description })

// One dossier whose first read after the first save fails.
function createDossierFixture(lostSave: boolean) {
  let draft = initialDraft
  let failRead = false
  const saves: (string | null)[] = []
  const entry = () => dossierEntry(draft)
  const gateway = {
    async call(operation: string, args: Record<string, unknown> = {}) {
      if (operation === "dossiers") return { dossiers: [entry()] }
      if (operation === "dossierEdit") return { ...draft, expectedRevisionId: draft.revisionId }
      if (operation === "dossierSave") {
        const next = args.draft as DossierDraft
        if (lostSave && next.revisionId === draft.revisionId) {
          if (JSON.stringify(next) !== JSON.stringify(draft)) throw new Error("Retry changed the pending draft.")
          return entry()
        }
        if (next.expectedRevisionId !== draft.revisionId) throw new Error("Stale revision")
        saves.push(next.expectedRevisionId)
        draft = next
        if (lostSave && saves.length === 1) throw new Error("Save response was lost")
        failRead = !lostSave && saves.length === 1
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
  return { gateway, saves }
}

export function Dossier({ lostSave = false }: { lostSave?: boolean }) {
  const [{ gateway, saves }] = useState(() => createDossierFixture(lostSave))
  return <><DossierPanel sidebar={null} workspace={workspace} workspaceNavigation={navigation}
    activeIndex={index} indexes={indexes} sources={new Map([[workspace.id + "/" + index.shortKey, { folders: [], documents: [] }]])} gateway={gateway}
    uploads={new Map()} onUploadChange={() => {}}
    onHome={() => {}} onIndex={() => {}} onSources={() => {}} refreshSources={async () => {}} />
    <button onClick={() => document.querySelector("output")!.textContent = JSON.stringify(saves)}>Inspect saves</button>
    <output aria-label="Saved baselines" /></>
}

export function PinnedDossier({ mixedEndings = false }: { mixedEndings?: boolean }) {
  const [submitted, setSubmitted] = useState<DossierDraft>()
  const [initial] = useState<DossierDraft>(() => ({ ...initialDraft,
    mainPage: { ...initialDraft.mainPage, markdown: mixedEndings ? "A\rX\nB" : "A\r\nB",
      embeds: [{ statementRevisionId: "claim-revision", offset: mixedEndings ? 4 : 3 }] },
    statements: [{ id: "claim", revisionId: "claim-revision", markdown: "Pinned observation", sources: [] }],
  }))
  return <><DossierEditor initial={initial} documents={[]} onSave={async next => { setSubmitted(next); return dossierEntry(next) }}
    onSaved={() => {}} onCancel={() => {}} />
    <output aria-label="Submitted main page">{JSON.stringify(submitted?.mainPage)}</output></>
}

export function DossierBatch({ rejectRetry = false }: { rejectRetry?: boolean }) {
  const [draft, setDraft] = useState<DossierUploadDraft>()
  const [saved, setSaved] = useState<string[]>([])
  const [attempts, setAttempts] = useState<Record<string, unknown>[]>([])
  const gateway = {
    async call(operation: string, args: Record<string, unknown> = {}) {
      if (operation !== "dossierUpload") throw new Error("Unexpected operation")
      setAttempts(previous => [...previous, structuredClone(args)])
      if (args.fileName === "Retry.md") {
        if (rejectRetry && attempts.length) throw new DossierUploadRejected("Upload access denied.")
        throw new Error("Publication could not be confirmed")
      }
      setSaved(previous => [...previous, String(args.fileName)])
      return dossierEntry(initialDraft)
    },
  } as unknown as IndexGateway
  return <><DossierUpload scope={{ workspaceId: workspace.id, shortKey: index.shortKey, dossierId: initialDraft.dossierId }}
    folders={[]} gateway={gateway} needsSummary={false} disabled={false}
    pending={draft} onPendingChange={setDraft} onUploaded={async () => {}} />
    <output aria-label="Saved files">{JSON.stringify(saved)}</output>
    <output aria-label="Upload requests">{JSON.stringify(attempts)}</output></>
}
