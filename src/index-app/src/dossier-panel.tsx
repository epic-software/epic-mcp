import { useEffect, useState, type ReactNode } from "react"
import { FileText, FolderOpen, Plus, Search } from "lucide-react"
import { Alert, AlertDescription } from "@epic/web-ui/components/alert"
import { Button } from "@epic/web-ui/components/button"
import { Input } from "@epic/web-ui/components/input"

import { saveDossier } from "./dossier-save"
import { DossierEditor } from "./dossier-editor"
import { DossierReader } from "./dossier-reader"
import type { DossierUploadDraft } from "./dossier-upload"
import { IndexLayout, type WorkspaceNavigation } from "./index-layout"
import { newDossier, newPage, type DossierDraft, type DossierEntry, type DossierRead, type DossierScope } from "./dossier-model"
import type { IndexGateway } from "./gateway"
import { indexDocuments, indexKey, type IndexCatalog, type KnowledgeIndex, type Workspace } from "./index-navigation"

function message(failure: unknown) {
  return failure instanceof Error ? failure.message : "Could not complete the dossier operation."
}

function scope(index: KnowledgeIndex, dossierId: string): DossierScope {
  return { workspaceId: index.workspaceId, shortKey: index.shortKey, dossierId }
}

type IndexDossiers = { index: KnowledgeIndex } & ({ dossiers: DossierEntry[] } | { error: string })

export function DossierPanel({ sidebar, workspace, workspaceNavigation, activeIndex, indexes, catalog, gateway, uploads, onUploadChange, onHome, onIndex, onSources, refreshCatalog, onEditingChange }: {
  sidebar: ReactNode
  workspace: Workspace
  workspaceNavigation: WorkspaceNavigation
  activeIndex?: KnowledgeIndex
  indexes: KnowledgeIndex[]
  catalog: IndexCatalog
  gateway: IndexGateway
  uploads: ReadonlyMap<string, DossierUploadDraft>
  onUploadChange: (key: string, draft: DossierUploadDraft | undefined) => void
  onHome: () => void
  onIndex: (index: KnowledgeIndex) => void
  onSources: (index: KnowledgeIndex) => void
  refreshCatalog: () => Promise<void>
  onEditingChange?: (editing: boolean) => void
}) {
  const { call } = gateway
  const [groups, setGroups] = useState<IndexDossiers[]>()
  const [opened, setOpened] = useState<{ index: KnowledgeIndex; view: DossierRead }>()
  const [draft, setDraft] = useState<{ index: KnowledgeIndex; value: DossierDraft; focusPageId?: string }>()
  const [query, setQuery] = useState("")
  const [busy, setBusy] = useState(false)
  const [error, setError] = useState("")
  const [attempt, setAttempt] = useState(0)
  const workspaceCrumb = { ...workspaceNavigation, disabled: busy || workspaceNavigation.disabled }

  const editing = Boolean(draft)
  useEffect(() => onEditingChange?.(editing), [editing, onEditingChange])

  // biome-ignore lint/correctness/useExhaustiveDependencies(attempt): A retry reloads the same dossier list.
  useEffect(() => {
    const abort = new AbortController()
    void Promise.all(indexes.map(async (index): Promise<IndexDossiers> => {
      const { workspaceId, shortKey } = index
      try {
        const { dossiers } = await call("dossiers", { workspaceId, shortKey }, abort.signal)
        return { index, dossiers }
      } catch (failure) {
        return { index, error: message(failure) }
      }
    })).then((result) => { if (!abort.signal.aborted) setGroups(result) })
    return () => abort.abort()
  }, [call, indexes, attempt])

  async function open(index: KnowledgeIndex, entry: DossierEntry) {
    setError("")
    setBusy(true)
    try {
      const view = await call("dossier", { ...scope(index, entry.id), revisionId: entry.revisionId })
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
    rememberEntry(index, receipt)
    setDraft(undefined)
    setOpened(undefined)
    void readSaved(index, receipt)
  }

  async function readSaved(index: KnowledgeIndex, receipt: DossierEntry) {
    setBusy(true)
    try {
      const view = await call("dossier", { ...scope(index, receipt.id), revisionId: receipt.revisionId })
      remember(index, view)
    } catch (failure) {
      setError("Dossier saved. " + message(failure))
    } finally {
      setBusy(false)
    }
  }

  function rememberEntry(index: KnowledgeIndex, saved: DossierEntry) {
    setGroups((current) => current?.map((group) => indexKey(group.index) === indexKey(index) && "dossiers" in group
      ? { index, dossiers: [...group.dossiers.filter((entry) => entry.id !== saved.id), saved]
        .sort((left, right) => left.title.localeCompare(right.title)) }
      : group))
  }

  function remember(index: KnowledgeIndex, view: DossierRead) {
    rememberEntry(index, view.dossier)
    setOpened({ index, view })
  }

  async function refreshDossier(index: KnowledgeIndex, dossierId: string) {
    setError("")
    const [read, refreshed] = await Promise.allSettled([
      call("dossier", scope(index, dossierId)), refreshCatalog(),
    ])
    if (read.status === "fulfilled") remember(index, read.value)
    else setError(message(read.reason))
    if (refreshed.status === "rejected") setError(message(refreshed.reason))
  }

  if (draft) return <IndexLayout workspaceNavigation={{ ...workspaceCrumb, disabled: true }}
    crumbs={[{ title: draft.index.title, onSelect: () => onIndex(draft.index), disabled: true },
      { title: draft.value.title || "Create dossier" }]}>
    <section className="mx-auto max-w-4xl px-5 py-6">
      <DossierEditor initial={draft.value} focusPageId={draft.focusPageId} documents={indexDocuments(catalog, draft.index).documents}
        onSave={(next) => save(draft.index, next)} onSaved={(receipt) => saved(draft.index, receipt)} onCancel={() => setDraft(undefined)} />
    </section>
  </IndexLayout>

  if (opened) {
    const { index, view } = opened
    const { folders, documents } = indexDocuments(catalog, index)
    const uploadKey = indexKey(index) + "/" + view.dossier.id
    return <DossierReader key={uploadKey} view={view} indexTitle={index.title}
      workspaceNavigation={workspaceCrumb} scope={scope(index, view.dossier.id)}
      folders={folders} documents={documents} gateway={gateway} busy={busy} error={error}
      upload={uploads.get(uploadKey)} onUploadChange={(draft) => onUploadChange(uploadKey, draft)}
      onHome={onHome} onBack={() => onIndex(index)}
      onEdit={() => void edit(index, view.dossier)} onNewPage={(parent) => void edit(index, view.dossier, parent)}
      onUploaded={() => refreshDossier(index, view.dossier.id)} />
  }

  const failure = error &&
    <Alert variant="destructive" role="alert"><AlertDescription>{error}</AlertDescription></Alert>

  const term = query.trim().toLowerCase()
  const count = groups?.reduce((total, group) => total + ("dossiers" in group ? group.dossiers.length : 0), 0)

  return <IndexLayout sidebar={sidebar} onHome={onHome} workspaceNavigation={workspaceCrumb}
    crumbs={[{ title: activeIndex?.title ?? "Dashboard" }]}>
    <section aria-label={workspace.name + " dossiers"}>
      {failure && <div className="px-5 pt-4">{failure}</div>}
      {indexes.length === 0 ? <p className="px-5 py-6 text-sm text-muted-foreground">This workspace has no indexes yet.</p> : <>
        <div className="flex items-center gap-3 border-b px-5 py-3">
          <div className="relative min-w-0 max-w-md flex-1">
            <Search className="pointer-events-none absolute inset-s-3 top-1/2 size-4 -translate-y-1/2 text-muted-foreground" aria-hidden />
            <Input type="search" aria-label="Search dossiers" placeholder="Search dossiers…" className="ps-9"
              value={query} onChange={(event) => setQuery(event.target.value)} />
          </div>
          {count !== undefined && <span className="shrink-0 text-xs text-muted-foreground">{count} {count === 1 ? "dossier" : "dossiers"}</span>}
        </div>
        {groups ? groups.map((group) => {
          const { index } = group
          const visible = "dossiers" in group ? group.dossiers.filter(({ title, description }) =>
            title.toLowerCase().includes(term) || (description ?? "").toLowerCase().includes(term)) : []
          return <section key={indexKey(index)} aria-label={index.title}>
            <div className="flex flex-wrap items-center justify-between gap-2 border-b bg-muted/30 px-5 py-2">
              <h2 className="wrap-anywhere text-sm font-medium">{index.title}</h2>
              <div className="flex flex-wrap items-center gap-1">
                <Button type="button" size="sm" variant="ghost" disabled={busy} onClick={() => onSources(index)}>
                  <FolderOpen aria-hidden /> Sources
                </Button>
                <Button type="button" size="sm" variant="outline" disabled={busy || "error" in group} onClick={() => {
                  setError("")
                  setDraft({ index, value: newDossier() })
                }}><Plus aria-hidden /> Create dossier</Button>
              </div>
            </div>
            {"error" in group ? <div className="space-y-3 border-b px-5 py-4">
              <Alert variant="destructive" role="alert"><AlertDescription>{group.error}</AlertDescription></Alert>
              <Button type="button" variant="outline" size="sm" disabled={busy} onClick={() => {
                setGroups(undefined)
                setAttempt((value) => value + 1)
              }}>Try again</Button>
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
        }) : <p role="status" className="px-5 py-4 text-sm text-muted-foreground">Loading dossiers…</p>}
      </>}
    </section>
  </IndexLayout>
}
