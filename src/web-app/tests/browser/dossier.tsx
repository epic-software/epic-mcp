import { useEffect, useState } from "react"
import { DossierEditor } from "../../../web-features/knowledge-index/dossier-editor.tsx"
import { DossierUpload, type DossierUploadDraft } from "../../../web-features/knowledge-index/dossier-upload.tsx"
import { useIndexDossiers } from "../../../web-features/knowledge-index/index-dossiers.ts"
import { DossierPanel } from "../../../web-features/knowledge-index/dossier-panel.tsx"
import { newDossier, type DossierDraft, type DossierRead } from "@epic/web-features/knowledge-index/dossier-model"
import type { IndexGateway } from "@epic/web-features/knowledge-index/gateway"
import { ToolError } from "../../src/tools/tool-client.ts"
import { index, indexes, workspace } from "./index-data"

const emptyDraft = newDossier()
export const initialDraft: DossierDraft = { ...emptyDraft, title: "Design", executiveSummary: "Summary",
  mainPage: { ...emptyDraft.mainPage, title: "Overview", markdown: "Body" } }
export const dossierEntry = (draft: DossierDraft) => ({ id: draft.dossierId, revisionId: draft.revisionId, title: draft.title, description: draft.description })

const fail = async () => { throw new Error("Unexpected operation") }
const unexpected = { catalog: fail, sources: fail, document: fail, dossiers: fail, dossier: fail, dossierPage: fail, dossierSource: fail,
  dossierActivity: fail, dossierEditing: { draft: fail, save: fail, uploadSource: fail } } satisfies IndexGateway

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
  function current(draft: DossierDraft | undefined, dossierId: string) {
    if (!draft || draft.dossierId !== dossierId) throw new Error("Dossier is unavailable")
    return draft
  }
  const gateway: IndexGateway = {
    ...unexpected,
    async dossiers() {
      if (holdSavedRefresh && saves.length === 1 && !releaseRefresh) {
        await new Promise<void>(resolve => {
          releaseRefresh = resolve
          document.body.dataset.dossierRefresh = "pending"
        })
        document.body.dataset.dossierRefresh = "complete"
      }
      return { dossiers: [...stored.values()].map(dossierEntry) }
    },
    async dossier({ dossierId, revisionId }) {
      const draft = current(revisionId ? revisions.get(revisionId) : stored.get(dossierId), dossierId)
      if (failRead) { failRead = false; throw new Error("Read unavailable") }
      return { dossier: dossierEntry(draft), executiveSummary: draft.executiveSummary,
        mainPage: { ...draft.mainPage, revisionId: draft.revisionId, statements: [] }, subpages: [], sources: [] } satisfies DossierRead
    },
    dossierEditing: {
      ...unexpected.dossierEditing,
      async draft({ dossierId }) {
        const draft = current(stored.get(dossierId), dossierId)
        return { ...draft, expectedRevisionId: draft.revisionId }
      },
      async save({ draft: next }) {
        const previous = stored.get(next.dossierId)
        if (concurrentSave && previous && !lost) {
          lost = true
          record({ ...previous, revisionId: crypto.randomUUID(), title: "Concurrent revision" })
          throw new Error("Save response was lost")
        }
        if (lostRefusal && next.title === "Refused draft") {
          if (lost) throw new ToolError("write-rejected", "index_dossier_save", "Title was refused", { writeOutcome: "Rejected" })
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
      },
    },
  }
  return { gateway, saves, advance, resumeRefresh: () => releaseRefresh?.() }
}

type DossierFixtureOptions = {
  lostSave?: boolean; lostRefusal?: boolean; concurrentSave?: boolean
  holdSavedRefresh?: boolean
}

export function Dossier(options: DossierFixtureOptions) {
  const { lostSave, concurrentSave, holdSavedRefresh } = options
  const [{ gateway, saves, advance, resumeRefresh }] = useState(() => createDossierFixture(options))
  const { groups, read, remember } = useIndexDossiers(gateway)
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
  const [attempts, setAttempts] = useState<object[]>([])
  const gateway: IndexGateway = {
    ...unexpected,
    dossierEditing: { ...unexpected.dossierEditing, async uploadSource(request) {
      setAttempts(previous => [...previous, structuredClone(request)])
      if (request.fileName === "Retry.md") {
        if (rejectRetry && attempts.length) throw new ToolError("write-rejected", "index_dossier_upload", "Upload access denied.", { writeOutcome: "Rejected" })
        throw new Error("Publication could not be confirmed")
      }
      setSaved(previous => [...previous, request.fileName])
      return dossierEntry(initialDraft)
    } },
  }
  return <><DossierUpload scope={{ workspaceId: workspace.id, shortKey: index.shortKey, dossierId: initialDraft.dossierId }}
    folders={[]} gateway={gateway} needsSummary={false} disabled={false} allowed
    pending={draft} onPendingChange={setDraft} onUploaded={async () => {}} />
    <output aria-label="Saved files">{JSON.stringify(saved)}</output>
    <output aria-label="Upload requests">{JSON.stringify(attempts)}</output></>
}
