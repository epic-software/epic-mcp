import { useEffect, useState } from "react"
import { DossierEditor } from "../../src/features/index/dossier-editor.tsx"
import { DossierUpload, type DossierUploadDraft } from "../../src/features/index/dossier-upload.tsx"
import { useIndexDossiers } from "../../src/features/index/index-dossiers.ts"
import { DossierPanel } from "../../src/features/index/dossier-panel.tsx"
import { newDossier, type DossierDraft, type DossierRead } from "../../src/features/index/dossier-model.ts"
import { DossierWriteRejected, type IndexGateway } from "../../src/features/index/gateway.ts"
import { ToolError } from "@epic/web-ui/tools"
import { index, indexes, workspace } from "./index-data"

const emptyDraft = newDossier()
export const initialDraft: DossierDraft = { ...emptyDraft, title: "Design", executiveSummary: "Summary",
  mainPage: { ...emptyDraft.mainPage, title: "Overview", markdown: "Body" } }
export const dossierEntry = (draft: DossierDraft) => ({ id: draft.dossierId, revisionId: draft.revisionId, title: draft.title, description: draft.description })

// One dossier whose first read after the first save fails.
function createDossierFixture({ lostSave, lostRefusal, concurrentSave, holdSavedRefresh }: DossierFixtureOptions) {
  const stored = new Map([[initialDraft.dossierId, initialDraft]])
  const revisions = new Map([[initialDraft.revisionId, initialDraft]])
  let failRead = false
  let lost = false
  const saves: (string | null)[] = []
  let releaseRefresh: (() => void) | undefined
  function record(draft: DossierDraft) {
    stored.set(draft.dossierId, draft)
    revisions.set(draft.revisionId, draft)
  }
  function advance() {
    const current = stored.get(initialDraft.dossierId)
    if (current) record({ ...current, revisionId: crypto.randomUUID(), title: "Newest saved revision" })
  }
  const gateway = {
    async call(operation: string, args: Record<string, unknown> = {}) {
      if (operation === "dossiers") {
        if (holdSavedRefresh && saves.length === 1 && !releaseRefresh) {
          await new Promise<void>(resolve => {
            releaseRefresh = resolve
            document.body.dataset.dossierRefresh = "pending"
          })
          document.body.dataset.dossierRefresh = "complete"
        }
        return { dossiers: [...stored.values()].map(dossierEntry) }
      }
      if (operation === "dossierSave") {
        const next = args.draft as DossierDraft
        const previous = stored.get(next.dossierId)
        if (concurrentSave && previous && !lost) {
          lost = true
          record({ ...previous, revisionId: crypto.randomUUID(), title: "Concurrent revision" })
          throw new Error("Save response was lost")
        }
        if (lostRefusal && next.title === "Refused draft") {
          if (lost) throw new DossierWriteRejected("Title was refused")
          lost = true
          throw new Error("Save response was lost")
        }
        const replay = revisions.get(next.revisionId)
        if (lostSave && replay) {
          if (JSON.stringify(next) !== JSON.stringify(replay)) throw new Error("Retry changed the pending draft.")
          return dossierEntry(replay)
        }
        if (next.expectedRevisionId !== (previous?.revisionId ?? null)) throw new Error("Stale revision")
        saves.push(next.expectedRevisionId)
        record(next)
        if (lostSave && saves.length === 1) throw new Error("Save response was lost")
        failRead = !lostSave && !lostRefusal && saves.length === 1
        return dossierEntry(next)
      }
      const draft = typeof args.revisionId === "string" ? revisions.get(args.revisionId) : stored.get(String(args.dossierId))
      if (!draft || draft.dossierId !== args.dossierId) throw new Error("Dossier is unavailable")
      if (operation === "dossierEdit") return { ...draft, expectedRevisionId: draft.revisionId }
      if (operation === "dossier") {
        if (failRead) { failRead = false; throw new Error("Read unavailable") }
        return { dossier: dossierEntry(draft), executiveSummary: draft.executiveSummary,
          mainPage: { ...draft.mainPage, revisionId: draft.revisionId, statements: [] }, subpages: [], sources: [] } satisfies DossierRead
      }
      throw new Error("Unexpected operation " + operation)
    },
    canSummarize: false, hasDossiers: true, requestSummary: async () => {}, openLink: async () => {},
  } as unknown as IndexGateway
  return { gateway, saves, advance, resumeRefresh: () => releaseRefresh?.() }
}

type DossierFixtureOptions = {
  lostSave?: boolean; lostRefusal?: boolean; concurrentSave?: boolean
  holdSavedRefresh?: boolean
}

export function Dossier(options: DossierFixtureOptions) {
  const { lostSave, concurrentSave, holdSavedRefresh } = options
  const [{ gateway, saves, advance, resumeRefresh }] = useState(() => createDossierFixture(options))
  const { groups, read, remember } = useIndexDossiers(gateway.call)
  useEffect(() => {
    const abort = new AbortController()
    for (const target of indexes) void read(target, abort.signal)
    return () => abort.abort()
  }, [read])
  return <><DossierPanel sidebar={null} workspace={workspace} crumbs={[{ title: index.title }]} fallback={null}
    indexes={indexes} groups={groups} readGroup={target => { void read(target, new AbortController().signal) }}
    rememberEntry={remember} sources={new Map()} gateway={gateway}
    uploads={new Map()} onUploadChange={() => {}}
    onIndex={() => {}} onSources={() => {}} refreshSources={async () => {}} />
    {(lostSave || concurrentSave) && <button type="button" onClick={advance}>Save another revision</button>}
    {holdSavedRefresh && <button type="button" onClick={resumeRefresh}>Resume dossier list refresh</button>}
    <button type="button" onClick={() => document.querySelector("output")!.textContent = JSON.stringify(saves)}>Inspect saves</button>
    <output aria-label="Saved baselines" /></>
}

export function PinnedDossier({ mixedEndings = false, twoPins = false }: { mixedEndings?: boolean; twoPins?: boolean }) {
  const [submitted, setSubmitted] = useState<DossierDraft>()
  const [initial] = useState<DossierDraft>(() => ({ ...initialDraft,
    mainPage: { ...initialDraft.mainPage, markdown: mixedEndings ? "A\rX\nB" : "A\r\nB",
      embeds: [
        ...(twoPins ? [{ statementRevisionId: "claim-revision", offset: 0 }] : []),
        { statementRevisionId: "claim-revision", offset: mixedEndings ? 4 : 3 },
      ] },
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
        if (rejectRetry && attempts.length) throw new ToolError("write-rejected", "index_dossier_upload", "Upload access denied.", { writeOutcome: "Rejected" })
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
