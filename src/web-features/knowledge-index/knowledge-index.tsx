import { useHostCapabilities, useOpenItems } from "../host.tsx"
import { indexPageContext } from "./model-context.ts"
import { createToolRead, useToolRead } from "../tool-read.ts"
import { GatewayError } from "../errors.ts"
import { createWriteAttempt } from "../write.ts"
import type { Scope } from "@epic/web-ui/scope"
import { DraftMarker, useDraftSignal, usePageHome, useReportedDraft, useViewOnScreen } from "@epic/web-ui/chrome/leave-guard"
import { useCallback, useEffect, useEffectEvent, useLayoutEffect, useMemo, useRef, useState, useSyncExternalStore, type FormEvent, type ReactNode } from "react"
import { BookOpen, ChevronRight, FileText, Folder, FolderPlus, LayoutDashboard, ListChecks, Plus, RefreshCw, Upload } from "lucide-react"

import { Alert, AlertDescription } from "@epic/web-ui/components/alert"
import { Button } from "@epic/web-ui/components/button"
import { Collapsible, CollapsibleContent, CollapsibleTrigger } from "@epic/web-ui/components/collapsible"
import { Dialog, DialogContent, DialogDescription, DialogFooter, DialogHeader, DialogTitle } from "@epic/web-ui/components/dialog"
import { Input } from "@epic/web-ui/components/input"
import { Label } from "@epic/web-ui/components/label"
import { Select, SelectContent, SelectItem, SelectTrigger, SelectValue } from "@epic/web-ui/components/select"
import { Textarea } from "@epic/web-ui/components/textarea"

import { indexDestination, indexKey, indexView, indexWorkspace, sourceView, type IndexCatalog, type IndexDocument, type IndexLocation, type IndexScope, type Workspace } from "./navigation.ts"
import type { IndexGateway } from "./gateway.ts"
import { createLiveReads, inBatches, liveListTargets } from "./live-reads.ts"
import { HostAccessEnded, NotRead } from "./host-ended.tsx"
import { createIndexSources } from "./index-sources.ts"
import { useDeferredPage } from "@epic/web-ui/deferred-page"
import { UploadedMarkdown } from "./index-markdown.tsx"
import { cleanMarkdown, documentTitle } from "./document-title.ts"
import { MarkdownDropzone, prepareMarkdownUpload, uploadLimit } from "./markdown-upload.tsx"
import { attemptUpload, createUploadRequest, type UploadRequest } from "./upload-attempt.ts"
import { DossierPanel } from "./dossier-panel.tsx"
import { useIndexDossiers } from "./index-dossiers.ts"
import type { DossierUploadDraft } from "./dossier-upload.tsx"
import { useIndexWrites } from "./write-access.ts"

export type { IndexLocation } from "./navigation.ts"

/** Which workspace the pages show, as the shell knows it. */
export interface IndexWorkspaceChoice {
  /** The workspace that the address or the shell names. It is shown or it is missing: no other one takes its place. */
  requestedWorkspaceId?: string
  /** The workspace that an open draft holds on screen. */
  heldWorkspaceId?: string
  /** Without a request the first workspace of the catalog is shown. */
  discoverWorkspace?: boolean
  /** Where that discovery starts when the catalog has this workspace. It is part of no visit: the loaded catalog decides what it gives. */
  preferredWorkspaceId?: string
  /** The workspace that the form of a new index starts with. */
  preferredOwner?: string
  /** That form offers no other workspace. */
  fixedOwner?: boolean
  /** The shell already knows that the workspace cannot be shown. */
  unavailable?: boolean
}

/** What the view asks of the shell. The shell answers by passing another location. */
export interface IndexNavigation {
  open(to: IndexLocation): void
  /** Opens an index in its own workspace. Absent: `open` does. */
  openIndex?(to: IndexScope): void
  /** The catalog was read or changed. For a shell that has a picker of workspaces. */
  workspaces?(workspaces: readonly Workspace[]): void
  /** An index was made in this workspace. */
  createdIn?(workspaceId: string): void
  draftChanged?(hasDraft: boolean): void
}

export interface KnowledgeIndexesProps {
  gateway: IndexGateway
  location: IndexLocation
  workspace: IndexWorkspaceChoice
  navigation: IndexNavigation
  /** The scope of this workspace. The shell ends it with the workspace. */
  workspaceScope: Scope
  /** What a person can do about a workspace without indexes, in the words of the shell. */
  emptyGuidance?: ReactNode
}

type Action = "index" | "folder" | "upload"

/** The code of a read that the server behind live reads refused, because it has too many requests of the person. */
const tooManyRequestsCode = "EPICVIEW429"

/** Names a place, and so a visit. The members stand in one order, whatever object the shell passes. */
function locationKey(location: IndexLocation) {
  if (location.view === "home") return JSON.stringify({ view: location.view })
  const { view, workspaceId, shortKey } = location
  return JSON.stringify({ view, workspaceId, shortKey, documentId: location.view === "sources" ? location.documentId : undefined })
}

function errorMessage(error: unknown) {
  return error instanceof Error ? error.message : "Epic could not complete the Index operation."
}

type ReadVisit = {
  abort: AbortController
  refreshing: boolean
  dossierKeys?: string
  sourcesKey?: string
  documentId?: string
}

type SourcesVisit = { key: string; abort: AbortController; started: boolean }

function DocumentReader({ document, markdown, error, ended }: { document: IndexDocument; markdown?: string; error?: string; ended: boolean }) {
  const LocalCopyMark = useHostCapabilities().index?.localCopies?.Mark
  return <article aria-label={document.title}>
    <header className="mb-7 border-b pb-4">
      <h1 className="text-2xl leading-[1.1] font-semibold tracking-[-0.045em]">{document.title}</h1>
      <p className="mt-1 flex items-center gap-2 text-xs text-muted-foreground"><FileText className="size-4" aria-hidden />{document.originalFileName}</p>
      {LocalCopyMark && <div className="mt-2 empty:hidden"><LocalCopyMark kind="document" id={document.id} /></div>}
    </header>
    {ended && markdown === undefined ? <NotRead />
      : error ? <Alert variant="destructive"><AlertDescription>{error}</AlertDescription></Alert>
      : markdown === undefined ? <p role="status" className="text-sm text-muted-foreground">Loading Markdown…</p>
      : <UploadedMarkdown markdown={markdown} emptyMessage="This document is empty." />}
  </article>
}

/** What the shell cannot serve, in its own words, in the place of the button for it. */
function Unavailable({ statement }: { statement: string }) {
  return <p className="max-w-72 text-xs text-muted-foreground">{statement}</p>
}

/** The indexes of the workspaces: their dossiers, their sources and the documents in them. */
export function KnowledgeIndexes({ gateway, location: route, navigation, emptyGuidance, workspace: {
  requestedWorkspaceId, heldWorkspaceId, discoverWorkspace = false, preferredWorkspaceId, preferredOwner, fixedOwner = false,
  unavailable: workspaceUnavailable = false,
} }: KnowledgeIndexesProps) {
  const { index: capabilities, unavailable } = useHostCapabilities()
  const { localCopies, liveReads: live } = capabilities ?? {}
  const may = useIndexWrites(gateway)
  const { summaries } = gateway
  const place = locationKey(route)
  const sourceState = useMemo(() => createIndexSources((index, signal) =>
    gateway.sources({ workspaceId: index.workspaceId, shortKey: index.shortKey }, { signal })), [gateway])
  const { byIndex, pendingUploads, errors: sourceErrors } = useSyncExternalStore(sourceState.subscribe, sourceState.getSnapshot)
  const readVisit = useRef<ReadVisit>(null)
  const sourcesVisit = useRef<SourcesVisit>(null)
  const [refreshing, setRefreshing] = useState(false)
  // A server may not offer dossiers. The pages find out with one read, and after a refusal they ask for no more lists.
  const { groups, read: readDossiers, remember: rememberDossier, stateOf: dossierState, fail: failDossiers } = useIndexDossiers(gateway)

  // Every read that the person or a navigation starts makes the answer of a background re-read from before it stale.
  const liveReads = useMemo(() => createLiveReads(), [])
  const catalogRead = useToolRead(["indexCatalog"], signal => gateway.catalog({ signal }), {
    keepLastOn: error => error.kind === "transport" || error.code === "MOD101" || error.code === "MOD107" || live?.keepsLast(error) === true,
  })
  const { data: catalog, error: catalogError, update: updateRead } = catalogRead
  const loadError = catalogError?.message
  const tellWorkspaces = useEffectEvent((workspaces: readonly Workspace[]) => { navigation.workspaces?.(workspaces) })
  useEffect(() => { if (catalog) tellWorkspaces(catalog.workspaces) }, [catalog])
  function updateCatalog(update: (current: IndexCatalog) => IndexCatalog) {
    updateRead(current => current ? update(current) : undefined)
  }
  // The shell is the only source of the Index location. `visit` remounts the dossier panel for each navigation.
  const shownKey = JSON.stringify([requestedWorkspaceId, discoverWorkspace, place])
  const scopeId = catalog && indexWorkspace(catalog.workspaces, heldWorkspaceId ?? requestedWorkspaceId, discoverWorkspace, preferredWorkspaceId)?.id
  const [reopened, setReopened] = useState(0)
  const [action, setAction] = useState<Action>()
  const [editingDossier, setEditingDossier] = useState(false)
  const [dossierUploads, setDossierUploads] = useState<ReadonlyMap<string, DossierUploadDraft>>(() => new Map())
  const [uploadRetries, setUploadRetries] = useState<ReadonlyMap<string, UploadRequest>>(() => new Map())
  // A new index and a new folder have no ID of their own, so the attempt keeps the one that an identical repeat carries.
  const [indexAttempt] = useState(createWriteAttempt)
  const [folderAttempt] = useState(createWriteAttempt)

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
  // Ends when the person discards this page. Every write of the page carries it: what was not sent by then is not sent.
  const pageSignal = useDraftSignal()
  const onScreen = useViewOnScreen()
  const address = useRef(place)
  useLayoutEffect(() => { address.current = place }, [place])
  const tellDraft = useEffectEvent((open: boolean) => { navigation.draftChanged?.(open) })
  useLayoutEffect(() => { tellDraft(hasDraft) }, [hasDraft])
  const { key: visibleKey, value: shown, visit } = useDeferredPage(shownKey, { location: route, heldWorkspaceId, requestedWorkspaceId, discoverWorkspace }, {
    hold: editingDossier || Boolean(action), preserve: editingDossier,
  })
  const { location } = shown
  const shownRequest = visibleKey === shownKey ? heldWorkspaceId ?? requestedWorkspaceId
    : shown.heldWorkspaceId ?? shown.requestedWorkspaceId
  const shownWorkspaceId = catalog && indexWorkspace(catalog.workspaces, shownRequest, shown.discoverWorkspace, preferredWorkspaceId)?.id
  const readsKey = JSON.stringify([visibleKey, reopened])
  // biome-ignore lint/correctness/useExhaustiveDependencies(readsKey): A document snapshot belongs to one route and workspace visit.
  const documentStore = useMemo(() => createToolRead<{ markdown: string }>(), [readsKey])
  const documentRead = useSyncExternalStore(documentStore.subscribe, documentStore.getSnapshot)
  useLayoutEffect(() => {
    const scope = { abort: new AbortController(), refreshing: false }
    readVisit.current = scope
    setRefreshing(false)
    return () => {
      scope.abort.abort()
      documentStore.cancel()
      if (readVisit.current === scope) readVisit.current = null
    }
  }, [documentStore])
  const [workspaceId, setWorkspaceId] = useState("")
  const [lockedOwner, setLockedOwner] = useState<string>()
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
  useOpenItems("page", indexPageContext({ location, workspace, index, document: activeDocument }))
  const activeSourceError = index && sourceErrors.get(indexKey(index))
  const sourcesIndex = location.view === "sources" ? index : undefined
  const sourcesKey = sourcesIndex && indexKey(sourcesIndex)
  // Documents share the Sources list for their index, even while that list is still loading.
  useLayoutEffect(() => {
    if (!sourcesKey) return
    const scope = { key: sourcesKey, abort: new AbortController(), started: false }
    sourcesVisit.current = scope
    return () => {
      scope.abort.abort()
      sourcesVisit.current = null
    }
  }, [sourcesKey])
  const showDossierLists = location.view !== "sources"
  const uploadRetry = index && uploadRetries.get(indexKey(index))

  function openAction(next: Action, file?: File) {
    // A form that opens is another edit, so an attempt that ended unknown in an earlier form says nothing about it.
    indexAttempt.settle()
    folderAttempt.settle()
    setUploadNotice("")
    setActionError("")
    setDroppedFile(file)
    const owner = catalog?.workspaces.find(item => item.id === preferredOwner)?.id
    setWorkspaceId(owner ?? "")
    // The form keeps the policy it opened with when a chat link settles during editing.
    setLockedOwner(next === "index" && fixedOwner ? owner : undefined)
    setUploadFolder((next === "upload" ? uploadRetry?.folderId : undefined) ?? activeDocument?.folderId ?? folders[0]?.id ?? "")
    setAction(next)
  }

  const summarizeDocument = useCallback(async (targetIndex: IndexScope, document: IndexDocument, suggestTitle?: boolean) => {
    if (!summaries) return
    setUploadNotice("")
    setSummarizing(true)
    try {
      const target = { workspaceId: targetIndex.workspaceId, shortKey: targetIndex.shortKey, documentId: document.id }
      if (suggestTitle === undefined && document.title === document.originalFileName.slice(0, -3)) {
        const { markdown } = await gateway.document(target)
        suggestTitle = documentTitle(cleanMarkdown(markdown)) !== document.title
      }
      const { requestId, delivery } = await summaries.request({ ...target, suggestTitle: suggestTitle ?? false })
      if (delivery === "rejected") throw new Error("The host declined the summary request.")
      setUploadNotice(delivery === "accepted" ? "Summary requested in the conversation." : "Summary delivery is uncertain. Check the conversation before retrying.")
      for (let attempt = 0; attempt < 40; attempt++) {
        const status = await summaries.status({ requestId })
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
  }, [gateway, sourceState, summaries])

  const refreshSources = useCallback(async (targetIndex: IndexScope, signal?: AbortSignal) => {
    const recovered = await sourceState.refresh(targetIndex, signal)
    if (!recovered) return
    for (const upload of recovered) {
      const { receipt, created } = upload.result
      const key = receipt.destination.workspaceId + "/" + receipt.uploadId
      if (created && summaries && !summarizedUploads.current.has(key)) {
        summarizedUploads.current.add(key)
        summaryQueue.current = summaryQueue.current.then(() =>
          summarizeDocument(receipt.destination, upload.document, upload.suggestTitle))
      }
    }
  }, [sourceState, summaries, summarizeDocument])

  async function readSourceView(target: IndexScope) {
    const scope = sourcesVisit.current
    if (!scope || readVisit.current?.refreshing || live?.ended()) return
    liveReads.foreground()
    await refreshSources(target, scope.abort.signal).catch(() => undefined)
  }

  const loadDossierLists = useCallback(async (scope: ReadVisit, targets: readonly IndexScope[], force: boolean) => {
    const keys = JSON.stringify(targets.map(indexKey))
    if (!force && scope.dossierKeys === keys) return
    scope.dossierKeys = keys
    // After the access to the host has ended no list can be read; the page says so once.
    if (live?.ended()) return
    liveReads.foreground()
    // At most four lists are read at once. The host allows a person a limited number of requests a minute: once it
    // says there were too many, the lists not yet asked for are not sent and show that failure, with its retry.
    let throttled: string | undefined
    await inBatches(targets, 4, async target => {
      if (scope.abort.signal.aborted) return
      if (throttled !== undefined) return failDossiers(target, throttled)
      const failure = await readDossiers(target, scope.abort.signal)
      if (failure instanceof GatewayError && failure.code === tooManyRequestsCode) throttled = failure.message
    })
  }, [failDossiers, live, liveReads, readDossiers])

  const loadDocument = useCallback((scope: ReadVisit, target: IndexScope, document: IndexDocument, force: boolean) => {
    if (scope.abort.signal.aborted || (!force && scope.documentId === document.id) || live?.ended()) return
    scope.documentId = document.id
    // No background re-read reads a document, so this read makes none of their answers stale.
    return documentStore.load(signal => gateway.document({
      workspaceId: target.workspaceId, shortKey: target.shortKey, documentId: document.id,
    }, { signal }), undefined, scope.abort.signal)
  }, [documentStore, gateway, live])

  const loadSources = useCallback(async (scope: ReadVisit, target: IndexScope, force: boolean) => {
    if (live?.ended()) return
    const key = indexKey(target)
    if (!force) {
      const visit = sourcesVisit.current
      if (!visit || visit.key !== key || visit.started || scope.sourcesKey === key) return
      visit.started = true
      liveReads.foreground()
      await refreshSources(target, visit.abort.signal).catch(() => undefined)
      return
    }
    scope.sourcesKey = key
    liveReads.foreground()
    await refreshSources(target, scope.abort.signal).catch(() => undefined)
    const visit = sourcesVisit.current
    if (!scope.abort.signal.aborted && visit?.key === key) visit.started = true
  }, [live, liveReads, refreshSources])

  useEffect(() => {
    const scope = readVisit.current
    if (!scope || refreshing) return
    let obsolete = false
    // Defer the initial read until the visit survives React's development effect probe.
    queueMicrotask(() => {
      if (obsolete || scope.abort.signal.aborted || scope.refreshing) return
      if (sourcesIndex) {
        void loadSources(scope, sourcesIndex, false)
        if (activeDocument) void loadDocument(scope, sourcesIndex, activeDocument, false)
      } else if (showDossierLists) {
        void loadDossierLists(scope, dossierIndexes, false)
      }
    })
    return () => { obsolete = true }
  }, [activeDocument, dossierIndexes, loadDocument, loadDossierLists, loadSources, refreshing, showDossierLists, sourcesIndex])

  function retryDossiers(target: IndexScope) {
    const scope = readVisit.current
    if (!scope || scope.refreshing) return
    liveReads.foreground()
    void readDossiers(target, scope.abort.signal)
  }

  // A run of a local copy can change what is stored of an index. The first one makes the index, and a catalog that was
  // read before it does not have that index yet.
  function rereadIndex(target: IndexScope) {
    if (!catalog?.indexes.some(item => indexKey(item) === indexKey(target))) {
      liveReads.foreground()
      catalogRead.reload()
      return
    }
    retryDossiers(target)
    void refreshSources(target).catch(() => undefined)
  }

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
    // The shell has nothing to answer to the place that is on screen, so reopen the view here.
    if (locationKey(next) !== place) navigation.open(next)
    else setReopened(current => current + 1)
  }

  const toolbarBusy = busy || summarizing || Boolean(action)
  async function refreshIndex() {
    const scope = readVisit.current
    if (!scope || scope.refreshing || toolbarBusy || catalogRead.status === "loading") return
    scope.refreshing = true
    setRefreshing(true)
    liveReads.refreshed()
    try {
      const snapshot = await catalogRead.refresh(scope.abort.signal)
      if (scope.abort.signal.aborted || !snapshot?.data) return
      // After the access to the host has ended no read can succeed, and the page says so once.
      if (live?.ended()) return
      const { data } = snapshot
      const owner = indexWorkspace(data.workspaces, shownRequest, shown.discoverWorkspace, preferredWorkspaceId)
      const target = indexView(data, location, owner?.id)
      if (location.view === "sources") {
        if (!target.index) return
        const key = indexKey(target.index)
        await loadSources(scope, target.index, true)
        const currentSources = sourceState.getSnapshot().byIndex.get(key)
        const { activeDocument: document } = sourceView(target.index, location, currentSources)
        if (document) await loadDocument(scope, target.index, document, true)
      } else {
        await loadDossierLists(scope, target.dossierIndexes, true)
      }
    } finally {
      scope.refreshing = false
      if (readVisit.current === scope) setRefreshing(false)
    }
  }
  // Host reads are current, so while this page is in view it re-reads in the background: the catalog, and then on the
  // dashboard and on an index the dossier lists it shows, or on the sources of an index that index's sources list (not
  // the open document). With more than 20 indexes shown it reads only the lists that were never asked for, at most 20, so
  // a re-read stays within the requests a minute that the host allows a person; new and removed indexes still appear, and
  // the other lists follow on Refresh or navigation. It re-reads every minute, and when the window regains focus or comes
  // into view, at most once in 30 seconds after the last re-read or Refresh. A re-read keeps what is shown until its answer arrives and
  // shows no progress, leaves a read in flight alone, and shows its answer only when no other read started after it. A
  // failure keeps what is shown too, and only the end of the access is reported, because then no later re-read can succeed.
  const [liveEnded, setLiveEnded] = useState("")
  // The host reads say when any read meets the end of the access, so the page says so at once, whichever read met it.
  useEffect(() => {
    if (!live) return
    const end = () => setLiveEnded(live.endedMessage)
    const stop = live.onEnded(end)
    if (live.ended()) end()
    return stop
  }, [live])
  const liveReading = useRef(false)
  const rereadLive = useEffectEvent(async () => {
    const scope = readVisit.current
    if (!live || liveReading.current || !scope || scope.refreshing || toolbarBusy || catalogRead.status === "loading") return
    if (live.ended()) {
      setLiveEnded(live.endedMessage)
      return
    }
    const started = liveReads.begin()
    if (started === undefined) return
    const latest = () => liveReads.latest(started) && !scope.abort.signal.aborted && !scope.refreshing
    liveReading.current = true
    try {
      const data = await gateway.catalog({ signal: scope.abort.signal })
      if (!latest()) return
      updateRead(data)
      const owner = indexWorkspace(data.workspaces, shownRequest, shown.discoverWorkspace, preferredWorkspaceId)
      const target = indexView(data, location, owner?.id)
      if (location.view === "sources") {
        if (target.index) await sourceState.refresh(target.index, scope.abort.signal, { quiet: true, latest }).catch(() => undefined)
        return
      }
      scope.dossierKeys = JSON.stringify(target.dossierIndexes.map(indexKey))
      // A list that is shown is not read again once another read started (the read itself checks `latest`); an index
      // without a list still gets one.
      await inBatches(liveListTargets(target.dossierIndexes, dossierState), 4,
        index => readDossiers(index, scope.abort.signal, { quiet: true, latest }))
    } catch {
      // A failed re-read keeps what is shown. The end of the access reaches the page through the host reads.
    } finally {
      liveReading.current = false
    }
  })
  useEffect(() => {
    if (!live || liveEnded) return
    let inView = true
    const reread = () => { if (inView && document.visibilityState === "visible") void rereadLive() }
    // A widget that is scrolled out of the conversation, such as one of an earlier answer, does not read.
    const observer = typeof IntersectionObserver === "function" ? new IntersectionObserver(entries => {
      const visible = entries.some(entry => entry.isIntersecting)
      const entering = visible && !inView
      inView = visible
      if (entering) reread()
    }) : undefined
    observer?.observe(document.body)
    const timer = setInterval(reread, 60_000)
    window.addEventListener("focus", reread)
    document.addEventListener("visibilitychange", reread)
    return () => {
      clearInterval(timer)
      observer?.disconnect()
      window.removeEventListener("focus", reread)
      document.removeEventListener("visibilitychange", reread)
    }
  }, [live, liveEnded])
  // While its own refresh runs the button stays focusable and only reports that it is busy, so keyboard focus is not lost.
  // The dossier reader and editor have no refresh: they show one opened revision or an unsaved draft, and reopening reads again.
  const refreshAction = <>
    <Button type="button" variant="ghost" size="icon-sm" aria-label="Refresh Index" title="Refresh Index"
      aria-busy={refreshing} aria-disabled={refreshing || toolbarBusy || catalogRead.status === "loading" || undefined}
      onClick={() => { void refreshIndex() }}>
      <RefreshCw aria-hidden className={refreshing ? "motion-safe:animate-spin" : undefined} />
    </Button>
    {refreshing && <p role="status" className="sr-only">Refreshing Index…</p>}
  </>
  const catalogFeedback = (liveEnded || loadError) && <div className="p-5">
    <Alert variant="destructive" role="alert"><AlertDescription>{liveEnded || loadError}</AlertDescription></Alert>
  </div>

  const allowed = action === "index" ? may.createIndex : action === "folder" ? may.createFolder : may.upload
  async function submit(event: FormEvent<HTMLFormElement>) {
    event.preventDefault()
    const { createIndex, createFolder, upload } = gateway
    if (busy || !action || !allowed || (action === "index" && (!workspaceId || (lockedOwner && workspaceId !== lockedOwner)))) return
    const fields = new FormData(event.currentTarget)
    const field = (name: string) => String(fields.get(name) ?? "").trim()
    // An answer opens a page only for a person who is still where the write started. Back leads elsewhere meanwhile.
    const stayed = () => onScreen() && address.current === place
    setBusy(true)
    setActionError("")
    try {
      if (action === "index") {
        if (!createIndex) return
        const saved = await indexAttempt.send({
          workspaceId, shortKey: field("shortKey"), title: field("title"), description: field("description"),
        }, request => createIndex(request, { signal: pageSignal }))
        updateCatalog(current => ({ ...current, indexes: [...current.indexes.filter(item => indexKey(item) !== indexKey(saved)), saved] }))
        setDraftActive(hasRetainedDraft)
        if (stayed()) {
          navigation.createdIn?.(saved.workspaceId)
          if (saved.workspaceId === scopeId) navigate({ view: "home" })
        }
      } else if (index && action === "folder") {
        if (!createFolder) return
        const saved = await folderAttempt.send({
          workspaceId: index.workspaceId, shortKey: index.shortKey, name: field("name"),
        }, request => createFolder(request, { signal: pageSignal }))
        sourceState.rememberFolder(index, saved)
      } else if (index && upload) {
        const key = indexKey(index)
        const attempt = await attemptUpload(uploadRetry, async () => {
          const picked = fields.get("file")
          const file = picked instanceof File && picked.name ? picked : droppedFile
          if (!file) throw new Error("Choose a Markdown file.")
          return createUploadRequest({
            workspaceId: index.workspaceId, shortKey: index.shortKey, folderId: uploadFolder,
            ...await prepareMarkdownUpload(file, gateway.maximumUploadBytes), description: "",
          })
        }, request => upload(request, { signal: pageSignal }))
        // Reading the file takes time, and the person can discard the upload meanwhile. The call then refuses to start.
        if (pageSignal?.aborted) return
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
        if (stayed()) navigate({ view: "sources", workspaceId: index.workspaceId, shortKey: index.shortKey, documentId: result.receipt.documentId })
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

  const sourceNavigation = index && location.view === "sources" &&
    <nav aria-label="Source folders and documents" className="min-w-0 space-y-1 border-t border-sidebar-border p-3">
      <h2 className="px-2 text-xs font-medium uppercase tracking-wide text-muted-foreground">Folders</h2>
      {folders.map((folder) => <Collapsible key={folder.id} defaultOpen>
        <CollapsibleTrigger asChild>
          <Button variant="ghost" size="sm" className="group w-full justify-start rounded-md px-2 font-medium hover:bg-sidebar-accent hover:text-sidebar-accent-foreground">
            <ChevronRight className="motion-safe:transition-transform group-data-[state=open]:rotate-90" aria-hidden />
            <Folder aria-hidden /><span className="truncate">{folder.name}</span>
          </Button>
        </CollapsibleTrigger>
        <CollapsibleContent className="ms-4 border-s border-sidebar-border ps-2">
          {documents.filter((item) => item.folderId === folder.id).map((item) =>
            <Button key={item.id} variant="ghost" size="sm"
              className="w-full justify-start rounded-md px-2 hover:bg-sidebar-accent hover:text-sidebar-accent-foreground aria-[current=page]:bg-accent aria-[current=page]:text-signal" title={item.originalFileName}
              aria-current={item.id === activeDocument?.id ? "page" : undefined}
              disabled={toolbarBusy} onClick={() => navigate({ view: "sources", workspaceId: index.workspaceId, shortKey: index.shortKey, documentId: item.id })}>
              <FileText aria-hidden /><span className="truncate">{item.originalFileName}</span>
              {localCopies && <localCopies.Mark kind="document" id={item.id} compact />}
            </Button>)}
          {!documents.some((item) => item.folderId === folder.id) &&
            <p className="px-2 py-1 text-xs text-muted-foreground">No Markdown files</p>}
        </CollapsibleContent>
      </Collapsible>)}
    </nav>

  const indexRail = <aside aria-label="Epic Indexes" className="min-w-0">
      <div className="space-y-4 p-3">
        {may.createIndex && <Button type="button" className="w-full justify-start" disabled={toolbarBusy || !catalog?.workspaces.length}
          onClick={() => openAction("index")}><Plus aria-hidden /> Create index</Button>}
        <nav aria-label="Indexes" className="space-y-2">
          <h2 className="px-2 text-xs font-medium uppercase tracking-wide text-muted-foreground">Indexes</h2>
          <ul className="space-y-1">
            <li><Button type="button" variant="ghost"
              className="w-full justify-start gap-2 rounded-md px-2 hover:bg-sidebar-accent aria-[current=page]:bg-accent aria-[current=page]:text-signal" aria-current={!index ? "page" : undefined}
              disabled={toolbarBusy} onClick={openDashboard}>
              <LayoutDashboard className="text-muted-foreground" aria-hidden /> Dashboard
            </Button></li>
            {indexes.map((item) => <li key={indexKey(item)}>
              <Button type="button" variant="ghost"
                className="w-full justify-start gap-2 rounded-md px-2 hover:bg-sidebar-accent aria-[current=page]:bg-accent aria-[current=page]:text-signal" title={item.title}
                aria-current={index && indexKey(item) === indexKey(index) ? "page" : undefined} disabled={toolbarBusy}
                onClick={() => navigate(indexDestination("index", item))}>
                <BookOpen className="text-muted-foreground" aria-hidden />
                <span className="min-w-0 flex-1 truncate text-start">{item.title}</span>
              </Button>
            </li>)}
          </ul>
        </nav>
      </div>
      {sourceNavigation}
    </aside>

  const listWorkspace = location.view !== "sources" && !missing ? workspace : undefined
  const crumbs = listWorkspace ? [{ title: index?.title ?? "Dashboard" }]
    : index ? trail.map(({ title, destination }) => ({
      title, onSelect: destination ? () => navigate(indexDestination(destination, index)) : undefined, disabled: toolbarBusy,
    })) : [{ title: missing ? "Index not found" : "Epic Indexes" }]

  const actions = <>
        {refreshAction}
        {unavailable?.index?.localCopies ? <Unavailable statement={unavailable.index.localCopies} /> : localCopies && <localCopies.Action />}
        {sourcesIndex && index && <>
          {may.createFolder && <Button variant="outline" size="sm" disabled={toolbarBusy || !indexSources} onClick={() => openAction("folder")}>
            <FolderPlus aria-hidden /><span className="sr-only sm:not-sr-only">New folder</span>
          </Button>}
          {may.upload && <Button size="sm" disabled={toolbarBusy || (!folders.length && !uploadRetry)} onClick={() => openAction("upload")}>
            <Upload aria-hidden /><span className="sr-only sm:not-sr-only">{uploadRetry ? "Resume upload" : "Upload"}</span>
          </Button>}
          {activeDocument && (unavailable?.index?.summaries ? <Unavailable statement={unavailable.index.summaries} /> : may.summarize && <Button variant="outline" size="sm" disabled={toolbarBusy}
            onClick={() => void summarizeDocument(index, activeDocument)}>
            <ListChecks aria-hidden /><span className="sr-only sm:not-sr-only">{summarizing ? "Summarizing…" : "Summarize"}</span>
          </Button>)}
        </>}
      </>

  const fallback = !catalog ? !loadError && !liveEnded && <p role="status" className="p-5 text-sm text-muted-foreground">Loading Index…</p>
        : index ? <>
          {liveEnded ? !indexSources && <NotRead className="px-5 py-4 text-sm text-muted-foreground" /> : <>
            {activeSourceError && <div className="space-y-3 px-5 py-4">
              <Alert variant="destructive" role="alert"><AlertDescription>{activeSourceError}</AlertDescription></Alert>
              <Button type="button" variant="outline" size="sm" onClick={() => void readSourceView(index)}>Try again</Button>
            </div>}
            {!indexSources && !activeSourceError && <p role="status" className="px-5 py-4 text-sm text-muted-foreground">Loading sources…</p>}
          </>}
          <div className="min-w-0 px-5 py-6">
            {uploadNotice && <p role="status" className="mb-4 text-sm text-muted-foreground">{uploadNotice}</p>}
            {pendingUploads.some(upload => indexKey(upload.result.receipt.destination) === indexKey(index)) &&
              <Button type="button" variant="outline" disabled={toolbarBusy} onClick={async () => {
                setBusy(true)
                try { await refreshUpload(index) } finally { setBusy(false) }
              }}>Refresh uploaded document</Button>}
            {activeDocument ? <DocumentReader document={activeDocument} markdown={documentRead.data?.markdown} error={documentRead.error?.message} ended={Boolean(liveEnded)} />
              : <section>
                <h1 className="text-lg leading-[1.1] font-semibold tracking-[-0.045em]">Sources</h1>
                {index.description && <p className="mt-1 text-sm text-muted-foreground">{index.description}</p>}
                {folders.length > 0 && may.upload ? <div className="mt-5">
                  <MarkdownDropzone maximumBytes={gateway.maximumUploadBytes} disabled={toolbarBusy || Boolean(uploadRetry)} onChoose={([file]) => openAction("upload", file)} />
                </div> : indexSources && <p className="mt-2 text-sm text-muted-foreground">{folders.length > 0
                  ? documents.length > 0 ? "Choose a document to read it." : "This index has no documents yet."
                  : may.createFolder && may.upload ? "Create a folder to start uploading Markdown." : "This index has no documents yet."}</p>}
              </section>}
          </div>
        </> : missing ? <div className="p-5">
          <h1 className="text-lg leading-[1.1] font-semibold tracking-[-0.045em]">Index not found</h1>
          <p className="mt-1 text-sm text-muted-foreground">This workspace has no index with this key. Choose one of its indexes.</p>
        </div> : <div className="p-5">
          <h1 className="text-lg leading-[1.1] font-semibold tracking-[-0.045em]">Workspaces</h1>
          <p role={workspaceUnavailable ? "alert" : undefined} className="mt-1 text-sm text-muted-foreground">{workspaceUnavailable
            ? "The requested workspace is unavailable." : catalog.workspaces.length ? "Select a workspace." : "There is no workspace to show."}</p>
        </div>

  const indexDossiers = index && groups.get(indexKey(index))
  const pages = <>
    <DraftMarker label="Index" dirty={hasDraft} />
    <DossierPanel key={visit + reopened}
      sidebar={indexRail} workspace={listWorkspace} crumbs={crumbs} actions={actions} catalogFeedback={<>{catalogFeedback}{localCopies && <localCopies.Notice />}</>} fallback={fallback} emptyGuidance={emptyGuidance}
      indexes={dossierIndexes} groups={groups} readGroup={retryDossiers} rememberEntry={rememberDossier}
      sources={byIndex} gateway={gateway} onEditingChange={setEditingDossier} onOpenChange={setDossierOpen}
      uploads={dossierUploads} onUploadChange={changeDossierUpload} uploadSignal={pageSignal}
      onIndex={(item) => navigate(indexDestination("index", item))}
      refreshSources={refreshSources} sourceErrors={sourceErrors}
      onSources={(item) => navigate(indexDestination("upload", item))} />
    <Dialog open={Boolean(action)} onOpenChange={(open) => { if (!open && !busy) setAction(undefined) }}>
      <DialogContent className="knowledge-index-dialog-content" showCloseButton={!busy}>
        <DialogHeader>
          <DialogTitle>{actionTitle}</DialogTitle>
          <DialogDescription>{action === "index" ? "Choose the workspace that will own this index."
            : action === "folder" ? "Add a folder to the current index."
              : uploadRetry ? "Epic has yet to confirm this upload. Retry to check the original request."
                : "Choose a folder and a UTF-8 Markdown file" + (gateway.maximumUploadBytes === undefined ? "." : " up to " + uploadLimit(gateway.maximumUploadBytes) + ".")}</DialogDescription>
        </DialogHeader>
        <form onSubmit={submit} className="space-y-4">
          {action === "index" && <>
            <div className="space-y-2">
              <Label htmlFor="workspace-select">Workspace</Label>
              <Select value={workspaceId} onValueChange={setWorkspaceId} disabled={busy || Boolean(lockedOwner)}>
                <SelectTrigger id="workspace-select" className="w-full"><SelectValue placeholder="Choose a workspace" /></SelectTrigger>
                <SelectContent>{catalog?.workspaces.map((item) => <SelectItem key={item.id} value={item.id}>{item.name} ({item.code})</SelectItem>)}</SelectContent>
              </Select>
            </div>
            <div className="space-y-2"><Label htmlFor="index-key">Short key</Label><Input id="index-key" name="shortKey" maxLength={20} required disabled={busy} aria-describedby="index-key-help" />
              <p id="index-key-help" className="text-sm text-muted-foreground">Up to 20 lowercase letters, digits or hyphens.</p></div>
          </>}
          {action === "folder" && <div className="space-y-2"><Label htmlFor="folder-name">Folder name</Label><Input id="folder-name" name="name" maxLength={255} required disabled={busy} /></div>}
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
              <Input id="document-title" name="title" maxLength={200} required disabled={busy} /></div>
            <div className="space-y-2"><Label htmlFor="document-description">Description (optional)</Label>
              <Textarea id="document-description" name="description" disabled={busy} /></div>
          </>}
          {!allowed && action && <p role="status" className="text-sm">You can no longer save here. Copy what you need before you close.</p>}
          {actionError && <Alert variant="destructive" role="alert"><AlertDescription>{actionError}</AlertDescription></Alert>}
          <DialogFooter>
            <Button type="button" variant="outline" disabled={busy} onClick={() => setAction(undefined)}>
              {action === "upload" && uploadRetry ? "Pause upload" : "Cancel"}
            </Button>
            <Button variant="contrast" type="submit" disabled={busy || !allowed || (action === "index" && !workspaceId)}>
              {busy ? "Saving…" : action === "upload" && uploadRetry ? "Retry upload" : actionTitle}
            </Button>
          </DialogFooter>
        </form>
      </DialogContent>
    </Dialog>
  </>
  return <HostAccessEnded value={Boolean(liveEnded)}>
    {localCopies ? <localCopies.Page location={location} index={index} workspace={workspace} sources={indexSources}
      dossiers={indexDossiers?.state === "ready" ? indexDossiers.dossiers : undefined} busy={toolbarBusy} onChanged={rereadIndex}
      onOpenIndex={navigation.openIndex ?? (target => navigation.open({ view: "index", workspaceId: target.workspaceId, shortKey: target.shortKey }))}>
      {pages}
    </localCopies.Page> : pages}
  </HostAccessEnded>
}
