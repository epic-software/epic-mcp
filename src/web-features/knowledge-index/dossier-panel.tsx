import { useHostCapabilities, useOpenItems } from "../host.tsx"
import { dossierContext } from "./model-context.ts"
import { useEffect, useState, type ReactNode } from "react"
import type { AppBreadcrumb } from "@epic/web-ui/components/app-breadcrumbs"
import { FileText, FolderOpen, Plus, Search } from "lucide-react"
import { Alert, AlertDescription } from "@epic/web-ui/components/alert"
import { Button } from "@epic/web-ui/components/button"
import { Input } from "@epic/web-ui/components/input"

import { saveDossier } from "./dossier-save.ts"
import { DossierEditor, type DossierReloadResult } from "./dossier-editor.tsx"
import { DossierReader } from "./dossier-reader.tsx"
import { NotRead, useHostAccessEnded } from "./host-ended.tsx"
import type { DossierUploadDraft } from "./dossier-upload.tsx"
import { IndexLayout } from "./index-layout.tsx"
import type { IndexDossiers } from "./index-dossiers.ts"
import { newDossier, newPage, type DossierDraft, type DossierEntry, type DossierRead, type DossierScope } from "./dossier-model.ts"
import type { IndexDossierEditing, IndexGateway } from "./gateway.ts"
import { useIndexWrites } from "./write-access.ts"
import { indexDocuments, indexKey, type IndexScope, type IndexSources, type KnowledgeIndex, type Workspace } from "./navigation.ts"

function message(failure: unknown) {
  return failure instanceof Error ? failure.message : "Could not complete the dossier operation."
}

function scope(index: KnowledgeIndex, dossierId: string): DossierScope {
  return { workspaceId: index.workspaceId, shortKey: index.shortKey, dossierId }
}

/** Dossier edits are offered only for a gateway that has them. */
function editingOf({ dossierEditing }: IndexGateway): IndexDossierEditing {
  if (!dossierEditing) throw new Error("Dossiers cannot be changed here.")
  return dossierEditing
}

export function DossierPanel({ sidebar, actions, crumbs, catalogFeedback, workspace, fallback, emptyGuidance, indexes, groups, readGroup, rememberEntry, sources, gateway, uploads, onUploadChange, uploadSignal, onIndex, onSources, refreshSources, sourceErrors, onEditingChange, onOpenChange }: {
  sidebar: ReactNode
  actions?: ReactNode
  catalogFeedback?: ReactNode
  crumbs: AppBreadcrumb[]
  workspace?: Workspace
  fallback: ReactNode
  emptyGuidance?: ReactNode
  indexes: KnowledgeIndex[]
  groups: ReadonlyMap<string, IndexDossiers>
  readGroup: (index: IndexScope) => void
  rememberEntry: (index: IndexScope, entry: DossierEntry) => void
  sources: ReadonlyMap<string, IndexSources>
  gateway: IndexGateway
  uploads: ReadonlyMap<string, DossierUploadDraft>
  onUploadChange: (key: string, draft: DossierUploadDraft | undefined) => void
  uploadSignal?: AbortSignal
  onIndex: (index: KnowledgeIndex) => void
  onSources: (index: KnowledgeIndex) => void
  refreshSources: (index: IndexScope) => Promise<void>
  sourceErrors?: ReadonlyMap<string, string>
  onOpenChange?: (open: boolean) => void
  onEditingChange?: (editing: boolean) => void
}) {
  const LocalCopyMark = useHostCapabilities().index?.localCopies?.Mark
  const { saveDossier: maySave, upload: mayUpload } = useIndexWrites(gateway)
  const [opened, setOpened] = useState<{ index: KnowledgeIndex; view: DossierRead }>()
  const [draft, setDraft] = useState<{ index: KnowledgeIndex; value: DossierDraft; focusPageId?: string }>()
  const [editorVersion, setEditorVersion] = useState(0)
  const [query, setQuery] = useState("")
  const [busy, setBusy] = useState(false)
  const [error, setError] = useState("")
  const accessEnded = useHostAccessEnded()

  const editing = Boolean(draft)
  useOpenItems("detail", dossierContext(draft ? {
    index: draft.index, editing: true,
    dossier: draft.value.expectedRevisionId ? {
      id: draft.value.dossierId, revisionId: draft.value.expectedRevisionId, title: draft.value.title,
    } : undefined,
  } : opened && { index: opened.index, dossier: opened.view.dossier }))
  const hasOpenDossier = Boolean(opened || draft || busy)
  useEffect(() => { onOpenChange?.(hasOpenDossier); return () => onOpenChange?.(false) }, [hasOpenDossier, onOpenChange])
  useEffect(() => onEditingChange?.(editing), [editing, onEditingChange])

  function readSources(index: KnowledgeIndex) {
    return refreshSources(index).catch(() => undefined)
  }

  function sourceFeedback(index: KnowledgeIndex) {
    const failure = sourceErrors?.get(indexKey(index))
    return failure && !accessEnded && <div className="space-y-2">
      <Alert variant="destructive" role="alert"><AlertDescription>{failure}</AlertDescription></Alert>
      <Button type="button" variant="outline" onClick={() => void readSources(index)}>Retry sources</Button>
    </div>
  }

  function create(index: KnowledgeIndex) {
    setError("")
    setDraft({ index, value: newDossier() })
    void readSources(index)
  }

  async function open(index: KnowledgeIndex, entry: DossierEntry) {
    setError("")
    setBusy(true)
    try {
      if (!sources.has(indexKey(index))) void readSources(index)
      // The list can still show the previous revision while a post-save refresh is in flight.
      const view = await gateway.dossier(scope(index, entry.id))
      if (view.dossier.id !== entry.id) throw new Error("Epic returned a different dossier. Try opening it again.")
      setOpened({ index, view })
    } catch (failure) {
      setError(message(failure))
    } finally {
      setBusy(false)
    }
  }

  async function edit(index: KnowledgeIndex, entry: DossierEntry, newPageParent?: string | null) {
    setError("")
    setBusy(true)
    try {
      void readSources(index)
      const value = await editingOf(gateway).draft(scope(index, entry.id))
      const page = newPageParent !== undefined ? newPage() : undefined
      setDraft(page
        ? { index, value: { ...value, subpages: [...value.subpages, { page, parentPageId: newPageParent }] }, focusPageId: page.id }
        : { index, value })
    } catch (failure) {
      setError(message(failure))
    } finally {
      setBusy(false)
    }
  }

  async function save(index: KnowledgeIndex, next: DossierDraft): Promise<DossierEntry> {
    setBusy(true)
    setError("")
    try {
      return await saveDossier(editingOf(gateway), { workspaceId: index.workspaceId, shortKey: index.shortKey }, next)
    } finally {
      setBusy(false)
    }
  }

  function saved(index: KnowledgeIndex, receipt: DossierEntry) {
    setDraft(undefined)
    setOpened(undefined)
    void readSaved(index, receipt)
  }

  async function readSaved(index: KnowledgeIndex, receipt: DossierEntry) {
    setBusy(true)
    try {
      const view = await gateway.dossier(scope(index, receipt.id))
      if (view.dossier.id !== receipt.id) throw new Error("Epic returned a different dossier. Try opening it again.")
      remember(index, view)
    } catch (failure) {
      setError("Dossier saved. " + message(failure))
      readGroup(index)
    } finally {
      setBusy(false)
    }
  }

  function remember(index: KnowledgeIndex, view: DossierRead) {
    rememberEntry(index, view.dossier)
    setOpened({ index, view })
  }

  async function refreshDossier(index: KnowledgeIndex, dossierId: string) {
    setError("")
    void readSources(index)
    try {
      remember(index, await gateway.dossier(scope(index, dossierId)))
    } catch (failure) {
      setError(message(failure))
    }
  }

  async function reloadDraft(index: KnowledgeIndex, attempt: DossierDraft): Promise<DossierReloadResult> {
    if (attempt.expectedRevisionId === null) {
      const { dossiers } = await gateway.dossiers({ workspaceId: index.workspaceId, shortKey: index.shortKey })
      if (!dossiers.some(dossier => dossier.id === attempt.dossierId)) return "absent" as const
    }
    const target = scope(index, attempt.dossierId)
    const value = await editingOf(gateway).draft(target)
    if (value.dossierId !== target.dossierId) throw new Error("Epic returned a different dossier. Try loading it again.")
    if (value.revisionId === attempt.expectedRevisionId) return "unchanged"
    if (value.revisionId !== attempt.revisionId) return { loadSaved: () => loadCurrentDraft(index, target) }
    await loadCurrentDraft(index, target, value)
    return "loaded"
  }

  async function loadCurrentDraft(index: KnowledgeIndex, target: DossierScope, knownDraft?: DossierDraft) {
    const value = knownDraft ?? await editingOf(gateway).draft(target)
    const view = await gateway.dossier(target)
    if (value.dossierId !== target.dossierId || view.dossier.id !== target.dossierId || view.dossier.revisionId !== value.revisionId)
      throw new Error("The current dossier revision changed. Try loading it again.")
    remember(index, view)
    setDraft({ index, value })
    setEditorVersion(version => version + 1)
  }

  if (draft && draft.index.workspaceId === workspace?.id) return <IndexLayout
    crumbs={[{ title: draft.index.title, onSelect: () => onIndex(draft.index), disabled: true },
      { title: draft.value.title || "Create dossier" }]}>
    <section className="mx-auto max-w-4xl space-y-4 px-5 py-6">
      {sourceFeedback(draft.index)}
      <DossierEditor key={editorVersion} initial={draft.value} focusPageId={draft.focusPageId} documents={indexDocuments(sources.get(indexKey(draft.index)), draft.index).documents}
        sourcesAvailable={sources.has(indexKey(draft.index))} allowed={maySave} mayUpload={mayUpload} onSave={(next) => save(draft.index, next)} onSaved={(receipt) => saved(draft.index, receipt)} onCancel={() => setDraft(undefined)}
        onReload={(attempt) => reloadDraft(draft.index, attempt)} />
    </section>
  </IndexLayout>

  if (opened && opened.index.workspaceId === workspace?.id) {
    const { index, view } = opened
    const { folders, documents } = indexDocuments(sources.get(indexKey(index)), index)
    const uploadKey = indexKey(index) + "/" + view.dossier.id
    return <DossierReader key={uploadKey} view={view} indexTitle={index.title} scope={scope(index, view.dossier.id)}
      folders={folders} documents={documents} gateway={gateway} busy={busy} error={error} sourceFeedback={sourceFeedback(index)}
      upload={uploads.get(uploadKey)} onUploadChange={(draft) => onUploadChange(uploadKey, draft)} uploadSignal={uploadSignal}
      onBack={() => onIndex(index)}
      onEdit={() => void edit(index, view.dossier)} onNewPage={(parent) => void edit(index, view.dossier, parent)}
      onUploaded={() => refreshDossier(index, view.dossier.id)} />
  }

  // A host that offers no dossiers says so for all its indexes at once. The page shows that message once and lists the
  // indexes with the way to their sources: no list, no search, no retry that cannot help and nothing to create.
  const unavailable = indexes.map(index => groups.get(indexKey(index))).find(group => group?.state === "unavailable")
  if (workspace && unavailable) return <IndexLayout sidebar={sidebar} actions={actions} crumbs={crumbs}>
    {catalogFeedback}
    <section aria-label={workspace.name + " indexes"}>
      <p role="status" className="border-b px-5 py-4 text-sm text-muted-foreground">{unavailable.message}</p>
      {indexes.map(index => <section key={indexKey(index)} aria-label={index.title}
        className="flex flex-wrap items-center justify-between gap-2 border-b bg-muted/30 px-5 py-2">
        <h2 className="wrap-anywhere text-sm font-medium tracking-tight">{index.title}</h2>
        <Button type="button" size="sm" variant="ghost" onClick={() => onSources(index)}><FolderOpen aria-hidden /> Sources</Button>
      </section>)}
    </section>
  </IndexLayout>

  const failure = error && (accessEnded ? <NotRead />
    : <Alert variant="destructive" role="alert"><AlertDescription>{error}</AlertDescription></Alert>)

  const term = query.trim().toLowerCase()
  const count = indexes.reduce((total, index) => {
    const group = groups.get(indexKey(index))
    return total + (group?.state === "ready" ? group.dossiers.length : 0)
  }, 0)

  return <IndexLayout sidebar={sidebar} actions={actions} crumbs={crumbs}>
    {catalogFeedback}
    {workspace ? <section aria-label={workspace.name + " dossiers"}>
      {failure && <div className="px-5 pt-4">{failure}</div>}
      {indexes.length === 0 ? <div className="space-y-1 px-5 py-6 text-sm text-muted-foreground">
        <p>This workspace has no indexes yet.</p>
        {emptyGuidance && <div>{emptyGuidance}</div>}
      </div> : <>
        <div className="flex items-center gap-3 border-b px-5 py-3">
          <div className="relative min-w-0 max-w-md flex-1">
            <Search className="pointer-events-none absolute inset-s-3 top-1/2 size-4 -translate-y-1/2 text-muted-foreground" aria-hidden />
            <Input type="search" aria-label="Search dossiers" placeholder="Search dossiers…" className="ps-9"
              value={query} onChange={(event) => setQuery(event.target.value)} />
          </div>
          {indexes.some(index => groups.get(indexKey(index))?.state === "ready") &&
            <span className="shrink-0 text-xs text-muted-foreground">{count} {count === 1 ? "dossier" : "dossiers"}</span>}
        </div>
        {indexes.map(index => {
          const group = groups.get(indexKey(index))
          const visible = group?.state === "ready" ? group.dossiers.filter(({ title, description }) =>
            title.toLowerCase().includes(term) || (description ?? "").toLowerCase().includes(term)) : []
          return <section key={indexKey(index)} aria-label={index.title}>
            <div className="flex flex-wrap items-center justify-between gap-2 border-b bg-muted/30 px-5 py-2">
              <h2 className="wrap-anywhere text-sm font-medium tracking-tight">{index.title}</h2>
              {LocalCopyMark && <LocalCopyMark kind="index" index={index} />}
              <div className="flex flex-wrap items-center gap-1">
                <Button type="button" size="sm" variant="ghost" disabled={busy} onClick={() => onSources(index)}>
                  <FolderOpen aria-hidden /> Sources
                </Button>
                {maySave && <Button type="button" size="sm" variant="outline" disabled={busy || group?.state !== "ready"}
                  onClick={() => create(index)}><Plus aria-hidden /> Create dossier</Button>}
              </div>
            </div>
            {accessEnded && group?.state !== "ready" && group?.state !== "unavailable" ? <NotRead className="px-5 py-4 text-sm text-muted-foreground" />
              : !group || group.state === "loading" ? <p role="status" className="px-5 py-4 text-sm text-muted-foreground">Loading dossiers…</p>
              : group.state === "failed" ? <div className="space-y-3 border-b px-5 py-4">
                <Alert variant="destructive" role="alert"><AlertDescription>{group.error}</AlertDescription></Alert>
                <Button type="button" variant="outline" size="sm" disabled={busy} onClick={() => readGroup(index)}>Try again</Button>
              </div> : group.state === "unavailable" ? null : visible.length ? <ul>{visible.map((entry) => <li key={entry.id} className="border-b">
              <Button type="button" variant="ghost" disabled={busy} onClick={() => void open(index, entry)}
                className="h-auto w-full justify-start gap-3 rounded-none px-5 py-3.5 text-start whitespace-normal">
                <span className="flex size-9 shrink-0 items-center justify-center rounded-full border bg-background text-muted-foreground">
                  <FileText className="size-4" aria-hidden />
                </span>
                <span className="min-w-0 space-y-1">
                  <span className="block wrap-anywhere font-semibold">{entry.title}</span>
                  {entry.description && <span className="block wrap-anywhere text-xs font-normal text-muted-foreground">{entry.description}</span>}
                  {LocalCopyMark && <LocalCopyMark kind="dossier" index={index} id={entry.id} />}
                </span>
              </Button>
            </li>)}</ul> : <p className="border-b px-5 py-5 text-sm text-muted-foreground">
              {term && group.dossiers.length > 0 ? "No dossiers match your search." : "This index has no dossiers yet."}
            </p>}
          </section>
        })}
      </>}
    </section> : fallback}
  </IndexLayout>
}
