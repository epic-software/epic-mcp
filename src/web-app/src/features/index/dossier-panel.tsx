import { useModelContext } from "@epic/web-ui/components/model-context"
import { dossierContext } from "./model-context"
import { useCallback, useEffect, useRef, useState, type ReactNode } from "react"
import { FileText, FolderOpen, Plus, Search } from "lucide-react"
import { Alert, AlertDescription } from "@epic/web-ui/components/alert"
import { Button } from "@epic/web-ui/components/button"
import { Input } from "@epic/web-ui/components/input"

import { saveDossier } from "./dossier-save"
import { DossierEditor, type DossierReloadResult } from "./dossier-editor"
import { DossierReader } from "./dossier-reader"
import type { DossierUploadDraft } from "./dossier-upload"
import { IndexLayout } from "./index-layout"
import { newDossier, newPage, type DossierDraft, type DossierEntry, type DossierRead, type DossierScope } from "./dossier-model"
import type { IndexGateway } from "./gateway"
import { indexDocuments, indexKey, type IndexScope, type IndexSources, type KnowledgeIndex, type Workspace } from "./index-navigation"

function message(failure: unknown) {
  return failure instanceof Error ? failure.message : "Could not complete the dossier operation."
}

function scope(index: KnowledgeIndex, dossierId: string): DossierScope {
  return { workspaceId: index.workspaceId, shortKey: index.shortKey, dossierId }
}

type IndexDossiers = { state: "loading" } | { state: "failed"; error: string } | { state: "ready"; dossiers: DossierEntry[] }

export function DossierPanel({ sidebar, actions, catalogFeedback, workspace, activeIndex, indexes, sources, gateway, uploads, onUploadChange, uploadSignal, onIndex, onSources, refreshSources, sourceErrors, onEditingChange, onOpenChange, onListRead, reread }: {
  sidebar: ReactNode
  actions?: ReactNode
  catalogFeedback?: ReactNode
  workspace: Workspace
  activeIndex?: KnowledgeIndex
  indexes: KnowledgeIndex[]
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
  /** Receives each dossier list read that a changed catalog starts. The function must keep its identity between renders. */
  onListRead?: (read: Promise<void>) => void
  reread?: { current?: () => Promise<unknown> }
}) {
  const { call } = gateway
  const [groups, setGroups] = useState<ReadonlyMap<string, IndexDossiers>>(() => new Map())
  const groupReads = useRef(new Map<string, AbortController>())
  const [opened, setOpened] = useState<{ index: KnowledgeIndex; view: DossierRead }>()
  const [draft, setDraft] = useState<{ index: KnowledgeIndex; value: DossierDraft; focusPageId?: string }>()
  const [editorVersion, setEditorVersion] = useState(0)
  const [query, setQuery] = useState("")
  const [busy, setBusy] = useState(false)
  const [error, setError] = useState("")

  const editing = Boolean(draft)
  useModelContext("detail", dossierContext(draft ? {
    index: draft.index, editing: true,
    dossier: draft.value.expectedRevisionId ? {
      id: draft.value.dossierId, revisionId: draft.value.expectedRevisionId, title: draft.value.title,
    } : undefined,
  } : opened && { index: opened.index, dossier: opened.view.dossier }))
  const hasOpenDossier = Boolean(opened || draft || busy)
  useEffect(() => { onOpenChange?.(hasOpenDossier); return () => onOpenChange?.(false) }, [hasOpenDossier, onOpenChange])
  useEffect(() => onEditingChange?.(editing), [editing, onEditingChange])

  const readGroup = useCallback(async (index: KnowledgeIndex) => {
    const key = indexKey(index)
    groupReads.current.get(key)?.abort()
    const abort = new AbortController()
    groupReads.current.set(key, abort)
    setGroups(current => current.get(key)?.state === "ready" ? current : new Map(current).set(key, { state: "loading" }))
    function settle(result: IndexDossiers) {
      if (!abort.signal.aborted) setGroups(current => new Map(current).set(key, result))
    }
    try {
      const { dossiers } = await call("dossiers", { workspaceId: index.workspaceId, shortKey: index.shortKey }, abort.signal)
      settle({ state: "ready", dossiers })
    } catch (failure) {
      settle({ state: "failed", error: message(failure) })
    } finally {
      if (groupReads.current.get(key) === abort) groupReads.current.delete(key)
    }
  }, [call])

  useEffect(() => {
    const reads = groupReads.current
    for (const index of indexes) {
      const read = readGroup(index)
      onListRead?.(read)
    }
    return () => {
      for (const abort of reads.values()) abort.abort()
      reads.clear()
    }
  }, [indexes, readGroup, onListRead])

  useEffect(() => {
    if (!reread) return
    reread.current = () => Promise.all(indexes.map(readGroup))
    return () => { reread.current = undefined }
  }, [indexes, readGroup, reread])

  function readSources(index: KnowledgeIndex) {
    return refreshSources(index).catch(() => undefined)
  }

  function sourceFeedback(index: KnowledgeIndex) {
    const failure = sourceErrors?.get(indexKey(index))
    return failure && <div className="space-y-2">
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
      const view = await call("dossier", scope(index, entry.id))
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
      const value = await call("dossierEdit", scope(index, entry.id))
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
      return await saveDossier(gateway, { workspaceId: index.workspaceId, shortKey: index.shortKey }, next)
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
      const view = await call("dossier", scope(index, receipt.id))
      if (view.dossier.id !== receipt.id) throw new Error("Epic returned a different dossier. Try opening it again.")
      remember(index, view)
    } catch (failure) {
      setError("Dossier saved. " + message(failure))
      void readGroup(index)
    } finally {
      setBusy(false)
    }
  }

  function rememberEntry(index: KnowledgeIndex, saved: DossierEntry) {
    const key = indexKey(index)
    groupReads.current.get(key)?.abort()
    setGroups(current => {
      const group = current.get(key)
      const entries = group?.state === "ready" ? group.dossiers.filter(entry => entry.id !== saved.id) : []
      return new Map(current).set(key, { state: "ready", dossiers: [...entries, saved]
        .sort((left, right) => left.title.localeCompare(right.title)) })
    })
  }

  function remember(index: KnowledgeIndex, view: DossierRead) {
    rememberEntry(index, view.dossier)
    setOpened({ index, view })
  }

  async function refreshDossier(index: KnowledgeIndex, dossierId: string) {
    setError("")
    void readSources(index)
    try {
      remember(index, await call("dossier", scope(index, dossierId)))
    } catch (failure) {
      setError(message(failure))
    }
  }

  async function reloadDraft(index: KnowledgeIndex, attempt: DossierDraft): Promise<DossierReloadResult> {
    if (attempt.expectedRevisionId === null) {
      const { dossiers } = await call("dossiers", { workspaceId: index.workspaceId, shortKey: index.shortKey })
      if (!dossiers.some(dossier => dossier.id === attempt.dossierId)) return "absent" as const
    }
    const target = scope(index, attempt.dossierId)
    const value = await call("dossierEdit", target)
    if (value.dossierId !== target.dossierId) throw new Error("Epic returned a different dossier. Try loading it again.")
    if (value.revisionId === attempt.expectedRevisionId) return "unchanged"
    if (value.revisionId !== attempt.revisionId) return { loadSaved: () => loadCurrentDraft(index, target) }
    await loadCurrentDraft(index, target, value)
    return "loaded"
  }

  async function loadCurrentDraft(index: KnowledgeIndex, target: DossierScope, knownDraft?: DossierDraft) {
    const value = knownDraft ?? await call("dossierEdit", target)
    const view = await call("dossier", target)
    if (value.dossierId !== target.dossierId || view.dossier.id !== target.dossierId || view.dossier.revisionId !== value.revisionId)
      throw new Error("The current dossier revision changed. Try loading it again.")
    remember(index, view)
    setDraft({ index, value })
    setEditorVersion(version => version + 1)
  }

  if (draft) return <IndexLayout
    crumbs={[{ title: draft.index.title, onSelect: () => onIndex(draft.index), disabled: true },
      { title: draft.value.title || "Create dossier" }]}>
    <section className="mx-auto max-w-4xl space-y-4 px-5 py-6">
      {sourceFeedback(draft.index)}
      <DossierEditor key={editorVersion} initial={draft.value} focusPageId={draft.focusPageId} documents={indexDocuments(sources.get(indexKey(draft.index)), draft.index).documents}
        sourcesAvailable={sources.has(indexKey(draft.index))} onSave={(next) => save(draft.index, next)} onSaved={(receipt) => saved(draft.index, receipt)} onCancel={() => setDraft(undefined)}
        onReload={(attempt) => reloadDraft(draft.index, attempt)} />
    </section>
  </IndexLayout>

  if (opened) {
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

  const failure = error &&
    <Alert variant="destructive" role="alert"><AlertDescription>{error}</AlertDescription></Alert>

  const term = query.trim().toLowerCase()
  const count = indexes.reduce((total, index) => {
    const group = groups.get(indexKey(index))
    return total + (group?.state === "ready" ? group.dossiers.length : 0)
  }, 0)

  return <IndexLayout sidebar={sidebar} actions={actions}
    crumbs={[{ title: activeIndex?.title ?? "Dashboard" }]}>
    <section aria-label={workspace.name + " dossiers"}>
      {catalogFeedback}
      {failure && <div className="px-5 pt-4">{failure}</div>}
      {indexes.length === 0 ? <p className="px-5 py-6 text-sm text-muted-foreground">This workspace has no indexes yet.</p> : <>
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
              <h2 className="wrap-anywhere text-sm font-medium">{index.title}</h2>
              <div className="flex flex-wrap items-center gap-1">
                <Button type="button" size="sm" variant="ghost" disabled={busy} onClick={() => onSources(index)}>
                  <FolderOpen aria-hidden /> Sources
                </Button>
                <Button type="button" size="sm" variant="outline" disabled={busy || group?.state !== "ready"}
                  onClick={() => create(index)}><Plus aria-hidden /> Create dossier</Button>
              </div>
            </div>
            {!group || group.state === "loading" ? <p role="status" className="px-5 py-4 text-sm text-muted-foreground">Loading dossiers…</p>
              : group.state === "failed" ? <div className="space-y-3 border-b px-5 py-4">
                <Alert variant="destructive" role="alert"><AlertDescription>{group.error}</AlertDescription></Alert>
                <Button type="button" variant="outline" size="sm" disabled={busy} onClick={() => void readGroup(index)}>Try again</Button>
              </div> : visible.length ? <ul>{visible.map((entry) => <li key={entry.id} className="border-b">
              <Button type="button" variant="ghost" disabled={busy} onClick={() => void open(index, entry)}
                className="h-auto w-full justify-start gap-3 rounded-none px-5 py-3.5 text-start whitespace-normal">
                <span className="flex size-9 shrink-0 items-center justify-center rounded-full border bg-background text-muted-foreground">
                  <FileText className="size-4" aria-hidden />
                </span>
                <span className="min-w-0 space-y-1">
                  <span className="block wrap-anywhere font-semibold">{entry.title}</span>
                  {entry.description && <span className="block wrap-anywhere text-xs font-normal text-muted-foreground">{entry.description}</span>}
                </span>
              </Button>
            </li>)}</ul> : <p className="border-b px-5 py-5 text-sm text-muted-foreground">
              {term && group.dossiers.length > 0 ? "No dossiers match your search." : "This index has no dossiers yet."}
            </p>}
          </section>
        })}
      </>}
    </section>
  </IndexLayout>
}
