import { useModelContext } from "@epic/web-ui/components/model-context"
import { indexPageContext } from "./model-context"
import { useToolRead } from "@epic/web-ui/tool-read"
import { DraftMarker, useDraftSignal, usePageHome, useReportedDraft } from "@epic/web-ui/chrome/leave-guard"
import { useCallback, useEffect, useLayoutEffect, useMemo, useRef, useState, useSyncExternalStore, type FormEvent } from "react"
import { BookOpen, ChevronRight, FileText, Folder, FolderPlus, LayoutDashboard, ListChecks, Plus, RefreshCw, Upload } from "lucide-react"

import { Alert, AlertDescription } from "@epic/web-ui/components/alert"
import { Button } from "@epic/web-ui/components/button"
import { Collapsible, CollapsibleContent, CollapsibleTrigger } from "@epic/web-ui/components/collapsible"
import { Dialog, DialogContent, DialogDescription, DialogFooter, DialogHeader, DialogTitle } from "@epic/web-ui/components/dialog"
import { Input } from "@epic/web-ui/components/input"
import { Label } from "@epic/web-ui/components/label"
import { Select, SelectContent, SelectItem, SelectTrigger, SelectValue } from "@epic/web-ui/components/select"
import { Textarea } from "@epic/web-ui/components/textarea"

import { indexDestination, indexKey, indexView, sourceView, type IndexCatalog, type IndexDocument, type IndexLocation, type IndexScope, type KnowledgeIndex } from "./index-navigation"
import type { IndexGateway } from "./gateway"
import { createIndexSources } from "./index-sources"
import { indexHref } from "./routes"
import { useDeferredPage } from "../../lib/deferred-page"
import { IndexLayout } from "./index-layout"
import { UploadedMarkdown } from "./index-markdown"
import { cleanMarkdown, documentTitle, MarkdownDropzone, prepareMarkdownUpload } from "./markdown-upload"
import { attemptUpload, createUploadRequest, type UploadRequest } from "./upload-attempt"
import { DossierPanel } from "./dossier-panel"
import type { DossierUploadDraft } from "./dossier-upload"

type Action = "index" | "folder" | "upload"

function errorMessage(error: unknown) {
  return error instanceof Error ? error.message : "Epic could not complete the Index operation."
}

/** A read the header refresh runs again. It is set while the reader that owns the read is shown. */
type Reread = { current?: () => Promise<unknown> }

function DocumentReader({ index, document, gateway, reread }: {
  index: KnowledgeIndex; document: IndexDocument; gateway: IndexGateway; reread: Reread
}) {
  const { data, error, refresh } = useToolRead(["index_document_read", index.workspaceId, index.shortKey, document.id], signal => gateway.call("read", {
    workspaceId: index.workspaceId, shortKey: index.shortKey, documentId: document.id,
  }, signal))
  const markdown = data?.markdown
  // The header refresh waits for this read, so its busy state covers the open document too.
  useEffect(() => {
    reread.current = refresh
    return () => { reread.current = undefined }
  })

  return <article aria-label={document.title}>
    <header className="mb-7 border-b pb-4">
      <h1 className="text-2xl font-semibold tracking-tight">{document.title}</h1>
      <p className="mt-1 flex items-center gap-2 text-xs text-muted-foreground"><FileText className="size-4" aria-hidden />{document.originalFileName}</p>
    </header>
    {error ? <Alert variant="destructive"><AlertDescription>{error.message}</AlertDescription></Alert>
      : markdown === undefined ? <p role="status" className="text-sm text-muted-foreground">Loading Markdown…</p>
      : <UploadedMarkdown markdown={markdown} emptyMessage="This document is empty." />}
  </article>
}

export function IndexApp({ gateway, workspaceId: scopeId, chosen, workspaceUnavailable, route, hash, onRoute, onWorkspaces, onDraftChange, onCreatedWorkspace }: {
  gateway: IndexGateway
  workspaceId: string | undefined
  chosen: boolean
  workspaceUnavailable: boolean
  route: IndexLocation
  hash: string
  onRoute: (route: IndexLocation) => void
  onDraftChange: (hasDraft: boolean) => void
  onWorkspaces: (workspaces: IndexCatalog["workspaces"]) => void
  onCreatedWorkspace: (workspaceId: string) => void
}) {
  const { call: callIndex } = gateway
  const sourceState = useMemo(() => createIndexSources((index, signal) =>
    callIndex("sources", { workspaceId: index.workspaceId, shortKey: index.shortKey }, signal)), [callIndex])
  const { byIndex, pendingUploads, errors: sourceErrors } = useSyncExternalStore(sourceState.subscribe, sourceState.getSnapshot)
  const sourceViewRead = useRef<AbortController | null>(null)
  const documentReread = useRef<Reread["current"]>(undefined)
  const [refreshing, setRefreshing] = useState(false)
  const dossierReread = useRef<Reread["current"]>(undefined)
  const dossierListReads = useRef(new Set<Promise<void>>())
  const trackDossierListRead = useCallback((read: Promise<void>) => {
    dossierListReads.current.add(read)
    void read.finally(() => dossierListReads.current.delete(read))
  }, [])

  const catalogRead = useToolRead(["index_catalog"], signal => callIndex("catalog", {}, signal), { keepLastOn: () => true })
  const { data: catalog, error: catalogError, update: updateRead } = catalogRead
  const loadError = catalogError?.message
  useEffect(() => { if (catalog) onWorkspaces(catalog.workspaces) }, [catalog, onWorkspaces])
  function updateCatalog(update: (current: IndexCatalog) => IndexCatalog) {
    updateRead(current => current ? update(current) : undefined)
  }
  // The route is the only source of the Index location. `visit` remounts the dossier panel for each navigation.
  const shownKey = JSON.stringify([scopeId, hash])
  const [reopened, setReopened] = useState(0)
  const [action, setAction] = useState<Action>()
  const [editingDossier, setEditingDossier] = useState(false)
  const [dossierUploads, setDossierUploads] = useState<ReadonlyMap<string, DossierUploadDraft>>(() => new Map())
  const [uploadRetries, setUploadRetries] = useState<ReadonlyMap<string, UploadRequest>>(() => new Map())

  function changeDossierUpload(key: string, draft: DossierUploadDraft | undefined) {
    setDossierUploads(current => {
      const next = new Map(current)
      if (draft) next.set(key, draft)
      else next.delete(key)
      return next
    })
  }

  const hasRetainedDraft = editingDossier || dossierUploads.size > 0 || uploadRetries.size > 0
  const hasDraft = hasRetainedDraft || Boolean(action)
  const setDraftActive = useReportedDraft("Index", hasDraft)
  const uploadSignal = useDraftSignal()
  useLayoutEffect(() => { onDraftChange(hasDraft) }, [hasDraft, onDraftChange])
  const { value: shown, visit } = useDeferredPage(shownKey, { location: route, workspaceId: scopeId }, {
    hold: editingDossier || Boolean(action), preserve: editingDossier,
  })
  const { location, workspaceId: shownWorkspaceId } = shown
  const [workspaceId, setWorkspaceId] = useState("")
  const [uploadFolder, setUploadFolder] = useState("")
  const [droppedFile, setDroppedFile] = useState<File>()
  const [busy, setBusy] = useState(false)
  const [summarizing, setSummarizing] = useState(false)
  const [actionError, setActionError] = useState("")
  const [uploadNotice, setUploadNotice] = useState("")
  const summarizedUploads = useRef(new Set<string>())
  const summaryQueue = useRef(Promise.resolve())

  const { indexes, dossierIndexes, index, missing, workspace } = useMemo(
    () => indexView(catalog, location, shownWorkspaceId), [catalog, location, shownWorkspaceId],
  )
  const indexSources = index && byIndex.get(indexKey(index))
  const { folders, documents, activeDocument, trail } = sourceView(index, location, indexSources)
  useModelContext("page", indexPageContext({ location, workspace, index, document: activeDocument }))
  const activeSourceError = index && sourceErrors.get(indexKey(index))
  const sourceWorkspaceId = location.view === "sources" ? index?.workspaceId : undefined
  const sourceShortKey = location.view === "sources" ? index?.shortKey : undefined
  const uploadRetry = index && uploadRetries.get(indexKey(index))

  function openAction(next: Action, file?: File) {
    setUploadNotice("")
    setActionError("")
    setDroppedFile(file)
    // A workspace displayed for browsing is not a choice of owner.
    const defaultOwner = chosen ? scopeId : undefined
    setWorkspaceId(catalog?.workspaces.find(item => item.id === defaultOwner)?.id ?? "")
    setUploadFolder((next === "upload" ? uploadRetry?.folderId : undefined) ?? activeDocument?.folderId ?? folders[0]?.id ?? "")
    setAction(next)
  }

  const summarizeDocument = useCallback(async (targetIndex: IndexScope, document: IndexDocument, suggestTitle?: boolean) => {
    setUploadNotice("")
    setSummarizing(true)
    try {
      const target = { workspaceId: targetIndex.workspaceId, shortKey: targetIndex.shortKey, documentId: document.id }
      if (suggestTitle === undefined && document.title === document.originalFileName.slice(0, -3)) {
        const { markdown } = await callIndex("read", target)
        suggestTitle = documentTitle(cleanMarkdown(markdown)) !== document.title
      }
      const { requestId, delivery } = await gateway.requestSummary({ ...target, suggestTitle: suggestTitle ?? false })
      if (delivery === "rejected") throw new Error("The host declined the summary request.")
      setUploadNotice(delivery === "accepted" ? "Summary requested in the conversation." : "Summary delivery is uncertain. Check the conversation before retrying.")
      for (let attempt = 0; attempt < 40; attempt++) {
        const status = await callIndex("summaryStatus", { requestId })
        if (status.completed) {
          sourceState.update(targetIndex, current => ({
            ...current,
            documents: current.documents.map((item) => item.id === document.id && item.folderId === document.folderId
              ? { ...item, description: status.description, title: status.title } : item),
          }))
          setUploadNotice("Summary saved.")
          return
        }
        await new Promise((resolve) => setTimeout(resolve, 2_000))
      }
      setUploadNotice("Summary is still pending. Check the conversation and reopen Index after it finishes.")
    } catch (error) {
      setUploadNotice(errorMessage(error))
    } finally {
      setSummarizing(false)
    }
  }, [callIndex, gateway, sourceState])

  const refreshSources = useCallback(async (targetIndex: IndexScope, signal?: AbortSignal) => {
    const recovered = await sourceState.refresh(targetIndex, signal)
    if (!recovered) return
    for (const upload of recovered) {
      const { receipt, created } = upload.result
      const key = receipt.destination.workspaceId + "/" + receipt.uploadId
      if (created && gateway.canMessage && !summarizedUploads.current.has(key)) {
        summarizedUploads.current.add(key)
        summaryQueue.current = summaryQueue.current.then(() =>
          summarizeDocument(receipt.destination, upload.document, upload.suggestTitle))
      }
    }
  }, [gateway.canMessage, sourceState, summarizeDocument])

  const readSourceView = useCallback(async (targetIndex: IndexScope) => {
    sourceViewRead.current?.abort()
    const abort = new AbortController()
    sourceViewRead.current = abort
    await refreshSources(targetIndex, abort.signal).catch(() => undefined)
  }, [refreshSources])

  useEffect(() => {
    if (!sourceWorkspaceId || !sourceShortKey) return
    void readSourceView({ workspaceId: sourceWorkspaceId, shortKey: sourceShortKey })
    return () => sourceViewRead.current?.abort()
  }, [readSourceView, sourceWorkspaceId, sourceShortKey])

  async function refreshUpload(targetIndex: IndexScope) {
    setUploadNotice("Markdown uploaded.")
    try {
      await refreshSources(targetIndex)
    } catch (error) {
      setUploadNotice("Markdown uploaded. " + errorMessage(error))
    }
  }

  function navigate(next: IndexLocation) {
    setEditingDossier(false)
    setUploadNotice("")
    if (next.view !== "home" && next.workspaceId !== scopeId) return
    const moved = indexHref(next) !== hash
    // The same hash brings no route change, so reopen the view here.
    if (moved) onRoute(next)
    else setReopened(current => current + 1)
  }

  const toolbarBusy = busy || summarizing || Boolean(action)
  // One refresh covers the catalog, the Sources of the shown index, the open document and the dossier lists. None of these reads rejects.
  async function refreshIndex() {
    if (refreshing) return
    setRefreshing(true)
    const earlierReads = new Set(dossierListReads.current)
    try {
      await Promise.all([
        catalogRead.refresh(),
        sourceWorkspaceId && sourceShortKey ? readSourceView({ workspaceId: sourceWorkspaceId, shortKey: sourceShortKey }) : undefined,
        documentReread.current?.(),
      ])
      const refreshed = [...dossierListReads.current].filter(read => !earlierReads.has(read))
      // A failed catalog read can retain the same list scope. Refresh that scope explicitly.
      if (refreshed.length) await Promise.all(refreshed)
      else await dossierReread.current?.()
    } finally { setRefreshing(false) }
  }
  // While its own refresh runs the button stays focusable and only reports that it is busy, so keyboard focus is not lost.
  // The dossier reader and editor have no refresh: they show one opened revision or an unsaved draft, and reopening reads again.
  const refreshAction = <>
    <Button type="button" variant="ghost" size="icon-sm" aria-label="Refresh Index" title="Refresh Index"
      aria-busy={refreshing} aria-disabled={refreshing || undefined}
      disabled={toolbarBusy || (!refreshing && catalogRead.status === "loading")} onClick={() => { void refreshIndex() }}>
      <RefreshCw aria-hidden className={refreshing ? "motion-safe:animate-spin" : undefined} />
    </Button>
    {refreshing && <p role="status" className="sr-only">Refreshing Index…</p>}
  </>
  const catalogFeedback = loadError && <div className="p-5">
    <Alert variant="destructive" role="alert"><AlertDescription>{loadError}</AlertDescription></Alert>
  </div>

  async function submit(event: FormEvent<HTMLFormElement>) {
    event.preventDefault()
    if (busy || !action || (action === "index" && (!workspaceId || (chosen && scopeId && workspaceId !== scopeId)))) return
    const fields = new FormData(event.currentTarget)
    const field = (name: string) => String(fields.get(name) ?? "").trim()
    setBusy(true)
    setActionError("")
    try {
      if (action === "index") {
        const saved = await callIndex("create", {
          workspaceId, shortKey: field("shortKey"), title: field("title"), description: field("description"),
        })
        updateCatalog(current => ({ ...current, indexes: [...current.indexes.filter(item => indexKey(item) !== indexKey(saved)), saved] }))
        setDraftActive(hasRetainedDraft)
        onCreatedWorkspace(saved.workspaceId)
        if (saved.workspaceId === scopeId) navigate({ view: "home" })
      } else if (index && action === "folder") {
        const saved = await callIndex("createFolder", {
          workspaceId: index.workspaceId, shortKey: index.shortKey, name: field("name"),
        })
        sourceState.rememberFolder(index, saved)
      } else if (index) {
        const key = indexKey(index)
        const attempt = await attemptUpload(uploadRetry, async () => {
          const picked = fields.get("file")
          const file = picked instanceof File && picked.name ? picked : droppedFile
          if (!file) throw new Error("Choose a Markdown file.")
          return createUploadRequest({
            workspaceId: index.workspaceId, shortKey: index.shortKey, folderId: uploadFolder,
            ...await prepareMarkdownUpload(file), description: "",
          })
        }, request => callIndex("upload", request))
        const retry = attempt.status === "failed" ? attempt.request : undefined
        setUploadRetries(current => {
          const next = new Map(current)
          if (retry !== undefined) next.set(key, retry)
          else next.delete(key)
          return next
        })
        if (attempt.status === "failed") throw attempt.error
        const { result, request } = attempt
        setAction(undefined)
        sourceState.rememberUpload({ result, suggestTitle: !request.title })
        navigate({ view: "sources", workspaceId: index.workspaceId, shortKey: index.shortKey, documentId: result.receipt.documentId })
        await refreshUpload(result.receipt.destination)
        return
      }
      setAction(undefined)
    } catch (error) {
      setActionError(errorMessage(error))
    } finally {
      setBusy(false)
    }
  }

  const actionTitle = action === "index" ? "Create index" : action === "folder" ? "Create folder" : "Upload Markdown"
  const openDashboard = () => navigate({ view: "home" })
  const [dossierOpen, setDossierOpen] = useState(false)
  usePageHome(dossierOpen || action ? openDashboard : undefined)

  const indexRail = <aside aria-label="Epic Indexes" className="min-w-0">
      <div className="space-y-4 p-3">
        <Button type="button" className="w-full justify-start" disabled={toolbarBusy || !catalog?.workspaces.length}
          onClick={() => openAction("index")}><Plus aria-hidden /> Create index</Button>
        <nav aria-label="Indexes" className="space-y-2">
          <h2 className="px-2 text-xs font-medium uppercase tracking-wide text-muted-foreground">Indexes</h2>
          <ul className="space-y-1">
            <li><Button type="button" variant={!index ? "secondary" : "ghost"}
              className="w-full justify-start gap-2 px-2" aria-current={!index ? "page" : undefined}
              disabled={toolbarBusy} onClick={openDashboard}>
              <LayoutDashboard className="text-muted-foreground" aria-hidden /> Dashboard
            </Button></li>
            {indexes.map((item) => <li key={indexKey(item)}>
              <Button type="button" variant={index && indexKey(item) === indexKey(index) ? "secondary" : "ghost"}
                className="w-full justify-start gap-2 px-2" title={item.title}
                aria-current={index && indexKey(item) === indexKey(index) ? "page" : undefined} disabled={toolbarBusy}
                onClick={() => navigate(indexDestination("index", item))}>
                <BookOpen className="text-muted-foreground" aria-hidden />
                <span className="min-w-0 flex-1 truncate text-start">{item.title}</span>
              </Button>
            </li>)}
          </ul>
        </nav>
      </div>
    </aside>

  return <>
    <DraftMarker label="Index" dirty={hasDraft} />
    {catalog && workspace && !missing && location.view !== "sources" ? <DossierPanel key={visit + reopened}
      sidebar={indexRail} workspace={workspace} actions={refreshAction} catalogFeedback={catalogFeedback}
      activeIndex={index} indexes={dossierIndexes} sources={byIndex} gateway={gateway} onEditingChange={setEditingDossier} onOpenChange={setDossierOpen} onListRead={trackDossierListRead} reread={dossierReread}
      uploads={dossierUploads} onUploadChange={changeDossierUpload} uploadSignal={uploadSignal}
      onIndex={(item) => navigate(indexDestination("index", item))}
      refreshSources={refreshSources} sourceErrors={sourceErrors}
      onSources={(item) => navigate(indexDestination("upload", item))} />
    : <IndexLayout sidebar={indexRail}
      crumbs={index ? trail.map(({ title, destination }) => ({
        title, onSelect: destination ? () => navigate(indexDestination(destination, index)) : undefined, disabled: toolbarBusy,
      })) : [{ title: missing ? "Index not found" : "Epic Indexes" }]}
      actions={<>
        {refreshAction}
        {index && <>
          <Button variant="outline" size="sm" disabled={toolbarBusy || !indexSources} onClick={() => openAction("folder")}>
            <FolderPlus aria-hidden /><span className="sr-only sm:not-sr-only">New folder</span>
          </Button>
          <Button size="sm" disabled={toolbarBusy || (!folders.length && !uploadRetry)} onClick={() => openAction("upload")}>
            <Upload aria-hidden /><span className="sr-only sm:not-sr-only">{uploadRetry ? "Resume upload" : "Upload"}</span>
          </Button>
          {activeDocument && gateway.canMessage && <Button variant="outline" size="sm" disabled={toolbarBusy}
            onClick={() => void summarizeDocument(index, activeDocument)}>
            <ListChecks aria-hidden /><span className="sr-only sm:not-sr-only">{summarizing ? "Summarizing…" : "Summarize"}</span>
          </Button>}
        </>}
      </>}>
      {catalogFeedback}
      {!catalog ? !loadError && <p role="status" className="p-5 text-sm text-muted-foreground">Loading Index…</p>
        : index ? <>
          {activeSourceError && <div className="space-y-3 px-5 py-4">
            <Alert variant="destructive" role="alert"><AlertDescription>{activeSourceError}</AlertDescription></Alert>
            <Button type="button" variant="outline" size="sm" onClick={() => void readSourceView(index)}>Try again</Button>
          </div>}
          {!indexSources && !activeSourceError && <p role="status" className="px-5 py-4 text-sm text-muted-foreground">Loading sources…</p>}
          <div className="grid lg:grid-cols-[minmax(10rem,15rem)_minmax(0,1fr)]">
            <nav aria-label="Source folders and documents" className="min-w-0 space-y-1 border-b bg-muted/20 p-3 lg:border-e lg:border-b-0">
              <h2 className="px-2 text-xs font-semibold text-muted-foreground">Folders</h2>
              {folders.map((folder) => <Collapsible key={folder.id} defaultOpen>
                <CollapsibleTrigger asChild>
                  <Button variant="ghost" size="sm" className="group w-full justify-start px-2 font-medium">
                    <ChevronRight className="transition-transform group-data-[state=open]:rotate-90" aria-hidden />
                    <Folder aria-hidden /><span className="truncate">{folder.name}</span>
                  </Button>
                </CollapsibleTrigger>
                <CollapsibleContent className="ml-4 border-l pl-2">
                  {documents.filter((item) => item.folderId === folder.id).map((item) =>
                    <Button key={item.id} variant={item.id === activeDocument?.id ? "secondary" : "ghost"} size="sm"
                      className="w-full justify-start px-2" title={item.originalFileName}
                      aria-current={item.id === activeDocument?.id ? "true" : undefined}
                      disabled={toolbarBusy} onClick={() => navigate({ view: "sources", workspaceId: index.workspaceId, shortKey: index.shortKey, documentId: item.id })}>
                      <FileText aria-hidden /><span className="truncate">{item.originalFileName}</span>
                    </Button>)}
                  {!documents.some((item) => item.folderId === folder.id) &&
                    <p className="px-2 py-1 text-xs text-muted-foreground">No Markdown files</p>}
                </CollapsibleContent>
              </Collapsible>)}
            </nav>
            <div className="min-w-0 px-5 py-6">
              {uploadNotice && <p role="status" className="mb-4 text-sm text-muted-foreground">{uploadNotice}</p>}
              {pendingUploads.some(upload => indexKey(upload.result.receipt.destination) === indexKey(index)) &&
                <Button type="button" variant="outline" disabled={toolbarBusy} onClick={async () => {
                  setBusy(true)
                  try { await refreshUpload(index) } finally { setBusy(false) }
                }}>Refresh uploaded document</Button>}
              {activeDocument ? <DocumentReader key={indexKey(index) + "/" + activeDocument.id} index={index} document={activeDocument} gateway={gateway} reread={documentReread} />
                : <section>
                  <h1 className="text-lg font-semibold">Sources</h1>
                  {index.description && <p className="mt-1 text-sm text-muted-foreground">{index.description}</p>}
                  {folders.length > 0 ? <div className="mt-5">
                    <MarkdownDropzone disabled={toolbarBusy || Boolean(uploadRetry)} onChoose={([file]) => openAction("upload", file)} />
                  </div> : indexSources && <p className="mt-2 text-sm text-muted-foreground">Create a folder to start uploading Markdown.</p>}
                </section>}
            </div>
          </div>
        </> : missing ? <div className="p-5">
          <h1 className="text-lg font-semibold">Index not found</h1>
          <p className="mt-1 text-sm text-muted-foreground">This workspace has no index with this key. Choose one of its indexes.</p>
        </div> : <div className="p-5">
          <h1 className="text-lg font-semibold">Workspaces</h1>
          <p role={workspaceUnavailable ? "alert" : undefined} className="mt-1 text-sm text-muted-foreground">{workspaceUnavailable
            ? "The requested workspace is unavailable." : catalog.workspaces.length ? "Select a workspace." : "Register an Epic workspace before creating an index."}</p>
        </div>}
    </IndexLayout>}
    <Dialog open={Boolean(action)} onOpenChange={(open) => { if (!open && !busy) setAction(undefined) }}>
      <DialogContent className="index-dialog-content" showCloseButton={!busy}>
        <DialogHeader>
          <DialogTitle>{actionTitle}</DialogTitle>
          <DialogDescription>{action === "index" ? "Choose the workspace that will own this index."
            : action === "folder" ? "Add a folder to the current index."
              : uploadRetry ? "Epic has yet to confirm this upload. Retry to check the original request."
                : "Choose a folder and a UTF-8 Markdown file up to 10 MiB."}</DialogDescription>
        </DialogHeader>
        <form onSubmit={submit} className="space-y-4">
          {action === "index" && <>
            <div className="space-y-2">
              <Label htmlFor="workspace-select">Workspace</Label>
              <Select value={workspaceId} onValueChange={setWorkspaceId} disabled={busy || (chosen && Boolean(scopeId))}>
                <SelectTrigger id="workspace-select" className="w-full"><SelectValue placeholder="Choose a workspace" /></SelectTrigger>
                <SelectContent>{catalog?.workspaces.map((item) => <SelectItem key={item.id} value={item.id}>{item.name} ({item.code})</SelectItem>)}</SelectContent>
              </Select>
            </div>
            <div className="space-y-2"><Label htmlFor="index-key">Short key</Label><Input id="index-key" name="shortKey" maxLength={20} required disabled={busy} /></div>
          </>}
          {action === "folder" && <div className="space-y-2"><Label htmlFor="folder-name">Folder name</Label><Input id="folder-name" name="name" required disabled={busy} /></div>}
          {action === "upload" && <>
            <div className="space-y-2">
              <Label htmlFor="upload-folder">Folder</Label>
              <Select value={uploadFolder} onValueChange={setUploadFolder} disabled={busy || Boolean(uploadRetry)}>
                <SelectTrigger id="upload-folder" className="w-full"><SelectValue /></SelectTrigger>
                <SelectContent>{folders.map((item) => <SelectItem key={item.id} value={item.id}>{item.name}</SelectItem>)}</SelectContent>
              </Select>
            </div>
            {uploadRetry ? <p className="break-all text-sm">{uploadRetry.fileName}</p> : <div className="space-y-2">
              <Label htmlFor="markdown-file">{droppedFile ? "Replace dropped file (optional)" : "Markdown file"}</Label>
              {droppedFile && <p className="break-all text-sm text-muted-foreground">{droppedFile.name}</p>}
              <Input id="markdown-file" type="file" name="file" accept=".md" required={!droppedFile} disabled={busy} />
            </div>}
          </>}
          {action === "index" && <>
            <div className="space-y-2"><Label htmlFor="document-title">Title</Label>
              <Input id="document-title" name="title" required disabled={busy} /></div>
            <div className="space-y-2"><Label htmlFor="document-description">Description (optional)</Label>
              <Textarea id="document-description" name="description" disabled={busy} /></div>
          </>}
          {actionError && <Alert variant="destructive" role="alert"><AlertDescription>{actionError}</AlertDescription></Alert>}
          <DialogFooter>
            <Button type="button" variant="outline" disabled={busy} onClick={() => setAction(undefined)}>
              {action === "upload" && uploadRetry ? "Pause upload" : "Cancel"}
            </Button>
            <Button type="submit" disabled={busy || (action === "index" && !workspaceId)}>
              {busy ? "Saving…" : action === "upload" && uploadRetry ? "Retry upload" : actionTitle}
            </Button>
          </DialogFooter>
        </form>
      </DialogContent>
    </Dialog>
  </>
}
