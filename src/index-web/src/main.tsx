import { useEffect, useMemo, useState, type FormEvent } from "react"
import { createRoot } from "react-dom/client"
import { applyHostStyleVariables, type McpUiHostContext } from "@modelcontextprotocol/ext-apps"
import { useApp } from "@modelcontextprotocol/ext-apps/react"
import { BookOpen, Check, ChevronRight, FileText, Folder, FolderPlus, LayoutDashboard, Link2, ListChecks, Plus, Upload } from "lucide-react"

import { Alert, AlertDescription } from "@epic/web-ui/components/alert"
import { Button } from "@epic/web-ui/components/button"
import { Collapsible, CollapsibleContent, CollapsibleTrigger } from "@epic/web-ui/components/collapsible"
import { Dialog, DialogContent, DialogDescription, DialogFooter, DialogHeader, DialogTitle } from "@epic/web-ui/components/dialog"
import { Input } from "@epic/web-ui/components/input"
import { Label } from "@epic/web-ui/components/label"
import { Select, SelectContent, SelectItem, SelectTrigger, SelectValue } from "@epic/web-ui/components/select"
import { Textarea } from "@epic/web-ui/components/textarea"

import { ThemeProvider } from "@epic/web-ui/components/theme-provider"
import { initializeTheme, type Theme } from "@epic/web-ui/theme"
import { indexDestination, indexKey, indexView, type IndexCatalog, type IndexDocument, type IndexFolder, type IndexLocation, type KnowledgeIndex } from "./index-navigation"

import { createIndexGateway, type IndexGateway } from "./gateway"
import { IndexLayout, type WorkspaceNavigation } from "./index-layout"
import { createIndexDiagramRenderer, IndexDiagramRenderer, IndexLinkOpener, IndexMarkdown as Markdown } from "./index-markdown"
import { cleanMarkdown, documentTitle, MarkdownDropzone, prepareMarkdownUpload } from "./markdown-upload"
import { DossierPanel } from "./dossier-panel"
import "./index.css"

type Action = "index" | "folder" | "upload"

function errorMessage(error: unknown) {
  return error instanceof Error ? error.message : "Epic could not complete the Index operation."
}

function DocumentReader({ index, document, gateway }: { index: KnowledgeIndex; document: IndexDocument; gateway: IndexGateway }) {
  const [markdown, setMarkdown] = useState<string>()
  const [error, setError] = useState("")

  useEffect(() => {
    const abort = new AbortController()
    void gateway.call<{ markdown: string }>("read", {
      workspaceId: index.workspaceId, shortKey: index.shortKey, documentId: document.id,
    }, abort.signal).then((result) => {
      if (!abort.signal.aborted) setMarkdown(result.markdown)
    }).catch((failure: unknown) => {
      if (!abort.signal.aborted) setError(errorMessage(failure))
    })
    return () => abort.abort()
  }, [gateway, index.workspaceId, index.shortKey, document.id])

  return <article aria-label={document.title}>
    <header className="mb-7 border-b pb-4">
      <h1 className="text-2xl font-semibold tracking-tight">{document.title}</h1>
      <p className="mt-1 flex items-center gap-2 text-xs text-muted-foreground"><FileText className="size-4" aria-hidden />{document.originalFileName}</p>
    </header>
    {error ? <Alert variant="destructive"><AlertDescription>{error}</AlertDescription></Alert>
      : markdown === undefined ? <p role="status" className="text-sm text-muted-foreground">Loading Markdown…</p>
      : <Markdown markdown={cleanMarkdown(markdown)} emptyMessage="This document is empty." />}
  </article>
}

function IndexApp({ gateway, projectKey }: { gateway: IndexGateway; projectKey?: string }) {
  const { call: callIndex } = gateway
  const [catalog, setCatalog] = useState<IndexCatalog>()
  const [{ location, visit }, setNavigation] = useState<{ location: IndexLocation; visit: number }>({
    location: { view: "home" }, visit: 0,
  })
  const [action, setAction] = useState<Action>()
  const [workspaceId, setWorkspaceId] = useState("")
  const [uploadFolder, setUploadFolder] = useState("")
  const [droppedFile, setDroppedFile] = useState<File>()
  const [busy, setBusy] = useState(false)
  const [summarizing, setSummarizing] = useState(false)
  const [actionError, setActionError] = useState("")
  const [uploadNotice, setUploadNotice] = useState("")
  const [loadError, setLoadError] = useState("")
  const [projectError, setProjectError] = useState("")

  useEffect(() => {
    const abort = new AbortController()
    void callIndex<IndexCatalog>("catalog", { projectKey }, abort.signal).then((result) => {
      if (!abort.signal.aborted) setCatalog(result)
    }).catch((error: unknown) => {
      if (!abort.signal.aborted) setLoadError(errorMessage(error))
    })
    return () => abort.abort()
  }, [callIndex, projectKey])

  const { indexes, dossierIndexes, index, workspace, folders, documents, activeDocument, trail } = useMemo(() => indexView(catalog, location), [catalog, location])

  function openAction(next: Action, file?: File) {
    setUploadNotice("")
    setActionError("")
    setDroppedFile(file)
    setWorkspaceId(workspace?.id ?? catalog?.workspaces[0]?.id ?? "")
    setUploadFolder(activeDocument?.folderId ?? folders[0]?.id ?? "")
    setAction(next)
  }

  async function summarizeDocument(targetIndex: KnowledgeIndex, document: IndexDocument, suggestTitle?: boolean) {
    setUploadNotice("")
    setSummarizing(true)
    try {
      const target = { workspaceId: targetIndex.workspaceId, shortKey: targetIndex.shortKey, documentId: document.id }
      if (suggestTitle === undefined && document.title === document.originalFileName.slice(0, -3)) {
        const { markdown } = await callIndex<{ markdown: string }>("read", target)
        suggestTitle = documentTitle(cleanMarkdown(markdown)) !== document.title
      }
      const { requestId, delivery } = await gateway.requestSummary({ ...target, suggestTitle: suggestTitle ?? false })
      if (delivery === "rejected") throw new Error("The host declined the summary request.")
      setUploadNotice(delivery === "accepted" ? "Summary requested in the conversation." : "Summary delivery is uncertain. Check the conversation before retrying.")
      for (let attempt = 0; attempt < 40; attempt++) {
        const status = await callIndex<{ completed: boolean; description: string; title: string }>("summaryStatus", { requestId })
        if (status.completed) {
          setCatalog((current) => current && {
            ...current,
            documents: current.documents.map((item) => item.id === document.id && item.folderId === document.folderId
              ? { ...item, description: status.description, title: status.title } : item),
          })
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
  }

  function navigate(next: IndexLocation) {
    setUploadNotice("")
    setProjectError("")
    setNavigation((current) => ({ location: next, visit: current.visit + 1 }))
  }

  async function linkProjectWorkspace() {
    if (!catalog?.projectKey || !workspace || busy) return
    setBusy(true)
    setProjectError("")
    try {
      const { workspaceId } = await callIndex<{ workspaceId: string }>("linkProjectWorkspace", {
        projectKey: catalog.projectKey, workspaceId: workspace.id,
      })
      setCatalog((current) => current && { ...current, projectWorkspaceId: workspaceId })
    } catch (error) {
      setProjectError(errorMessage(error))
    } finally {
      setBusy(false)
    }
  }

  const toolbarBusy = busy || summarizing || Boolean(action)

  async function submit(event: FormEvent<HTMLFormElement>) {
    event.preventDefault()
    if (busy || !action) return
    const fields = new FormData(event.currentTarget)
    const field = (name: string) => String(fields.get(name) ?? "").trim()
    setBusy(true)
    setActionError("")
    try {
      if (action === "index") {
        const saved = await callIndex<KnowledgeIndex>("create", {
          workspaceId, shortKey: field("shortKey"), title: field("title"), description: field("description"),
        })
        setCatalog((current) => current && { ...current, indexes: [...current.indexes, saved] })
        navigate({ view: "workspace", workspaceId: saved.workspaceId })
      } else if (index && action === "folder") {
        const saved = await callIndex<IndexFolder>("createFolder", {
          workspaceId: index.workspaceId, shortKey: index.shortKey, name: field("name"),
        })
        setCatalog((current) => current && { ...current, folders: [...current.folders, saved] })
      } else if (index) {
        const picked = fields.get("file")
        const file = picked instanceof File && picked.name ? picked : droppedFile
        if (!file) throw new Error("Choose a Markdown file.")
        const upload = await prepareMarkdownUpload(file)
        const saved = await callIndex<IndexDocument>("upload", {
          workspaceId: index.workspaceId, shortKey: index.shortKey, folderId: uploadFolder,
          ...upload, description: "",
        })
        setCatalog((current) => current && { ...current, documents: [...current.documents, saved] })
        navigate({ view: "sources", key: indexKey(index), documentId: saved.id })
        if (gateway.canMessage) void summarizeDocument(index, saved, !upload.title)
        else setUploadNotice("Markdown uploaded.")
      }
      setAction(undefined)
    } catch (error) {
      setActionError(errorMessage(error))
    } finally {
      setBusy(false)
    }
  }

  const actionTitle = action === "index" ? "Create index" : action === "folder" ? "Create folder" : "Upload Markdown"
  const workspaceNavigation: WorkspaceNavigation | undefined = catalog && workspace ? {
    current: workspace, workspaces: catalog.workspaces, disabled: toolbarBusy,
    onSelect: (workspaceId) => navigate({ view: "workspace", workspaceId }),
  } : undefined
  const openDashboard = () => navigate(workspace ? { view: "workspace", workspaceId: workspace.id } : { view: "home" })

  const indexRail = <aside aria-label="Epic Indexes" className="min-w-0">
      <div className="space-y-4 p-3">
        <Button type="button" className="w-full justify-start" disabled={toolbarBusy || !catalog?.workspaces.length}
          onClick={() => openAction("index")}><Plus aria-hidden /> Create index</Button>
        <nav aria-label="Indexes" className="space-y-2">
          <h2 className="px-2 text-xs font-medium uppercase tracking-wide text-muted-foreground">Indexes</h2>
          <ul className="space-y-1">
            <li><Button type="button" variant={!index ? "secondary" : "ghost"}
              className="w-full justify-start gap-2 px-2" aria-current={!index ? "page" : undefined}
              disabled={toolbarBusy || !workspace} onClick={openDashboard}>
              <LayoutDashboard className="text-muted-foreground" aria-hidden /> Dashboard
            </Button></li>
            {indexes.map((item) => <li key={indexKey(item)}>
              <Button type="button" variant={index && indexKey(item) === indexKey(index) ? "secondary" : "ghost"}
                className="w-full justify-start gap-2 px-2" title={item.title}
                aria-current={index && indexKey(item) === indexKey(index) ? "page" : undefined} disabled={toolbarBusy}
                onClick={() => navigate({ view: "index", key: indexKey(item) })}>
                <BookOpen className="text-muted-foreground" aria-hidden />
                <span className="min-w-0 flex-1 truncate text-start">{item.title}</span>
              </Button>
            </li>)}
          </ul>
        </nav>
      </div>
    </aside>

  return <>
    {catalog && workspace && workspaceNavigation && location.view !== "sources" ? <DossierPanel key={visit}
      sidebar={indexRail} workspace={workspace} workspaceNavigation={workspaceNavigation}
      activeIndex={index} indexes={dossierIndexes} catalog={catalog} gateway={gateway}
      onHome={openDashboard} onIndex={(item) => navigate({ view: "index", key: indexKey(item) })}
      projectError={projectError}
      projectControl={catalog.projectKey && (workspace.id === catalog.projectWorkspaceId
        ? <span className="flex items-center gap-2 text-sm text-muted-foreground" title="Linked project workspace">
          <Check className="size-4" aria-hidden /><span className="sr-only sm:not-sr-only">Project workspace</span>
        </span>
        : <Button variant="outline" size="sm" disabled={toolbarBusy} onClick={() => void linkProjectWorkspace()}>
          <Link2 aria-hidden /><span className="sr-only sm:not-sr-only">Link project to this workspace</span>
        </Button>)}
      refreshCatalog={async () => setCatalog(await callIndex<IndexCatalog>("catalog", { projectKey }))}
      onSources={(item) => navigate({ view: "sources", key: indexKey(item) })} />
    : <IndexLayout sidebar={indexRail} onHome={openDashboard} workspaceNavigation={workspaceNavigation}
      crumbs={index ? trail.map(({ title, destination }) => ({
        title, onSelect: destination ? () => navigate(indexDestination(destination, index)) : undefined, disabled: toolbarBusy,
      })) : [{ title: "Epic Indexes" }]}
      actions={index && <>
        <Button variant="outline" size="sm" disabled={toolbarBusy} onClick={() => openAction("folder")}>
          <FolderPlus aria-hidden /><span className="sr-only sm:not-sr-only">New folder</span>
        </Button>
        <Button size="sm" disabled={toolbarBusy || !folders.length} onClick={() => openAction("upload")}>
          <Upload aria-hidden /><span className="sr-only sm:not-sr-only">Upload</span>
        </Button>
        {activeDocument && gateway.canMessage && <Button variant="outline" size="sm" disabled={toolbarBusy}
          onClick={() => void summarizeDocument(index, activeDocument)}>
          <ListChecks aria-hidden /><span className="sr-only sm:not-sr-only">{summarizing ? "Summarizing…" : "Summarize"}</span>
        </Button>}
      </>}>
      {loadError ? <div className="p-5"><Alert variant="destructive" role="alert"><AlertDescription>{loadError}</AlertDescription></Alert></div>
        : !catalog ? <p role="status" className="p-5 text-sm text-muted-foreground">Loading Index…</p>
        : index ? <>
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
                      disabled={toolbarBusy} onClick={() => navigate({ view: "sources", key: indexKey(index), documentId: item.id })}>
                      <FileText aria-hidden /><span className="truncate">{item.originalFileName}</span>
                    </Button>)}
                  {!documents.some((item) => item.folderId === folder.id) &&
                    <p className="px-2 py-1 text-xs text-muted-foreground">No Markdown files</p>}
                </CollapsibleContent>
              </Collapsible>)}
            </nav>
            <div className="min-w-0 px-5 py-6">
              {uploadNotice && <p role="status" className="mb-4 text-sm text-muted-foreground">{uploadNotice}</p>}
              {activeDocument ? <DocumentReader key={indexKey(index) + "/" + activeDocument.id} index={index} document={activeDocument} gateway={gateway} />
                : <section>
                  <h1 className="text-lg font-semibold">Sources</h1>
                  {index.description && <p className="mt-1 text-sm text-muted-foreground">{index.description}</p>}
                  {folders.length > 0 ? <div className="mt-5">
                    <MarkdownDropzone disabled={toolbarBusy} onChoose={([file]) => openAction("upload", file)} />
                  </div> : <p className="mt-2 text-sm text-muted-foreground">Create a folder to start uploading Markdown.</p>}
                </section>}
            </div>
          </div>
        </> : <div className="p-5">
          <h1 className="text-lg font-semibold">Workspaces</h1>
          <p className="mt-1 text-sm text-muted-foreground">Register an Epic workspace before creating an index.</p>
        </div>}
    </IndexLayout>}
    <Dialog open={Boolean(action)} onOpenChange={(open) => { if (!open && !busy) setAction(undefined) }}>
      <DialogContent showCloseButton={!busy}>
        <DialogHeader>
          <DialogTitle>{actionTitle}</DialogTitle>
          <DialogDescription>{action === "index" ? "Choose the workspace that will own this index."
            : action === "folder" ? "Add a folder to the current index." : "Choose a folder and a UTF-8 Markdown file up to 10 MiB."}</DialogDescription>
        </DialogHeader>
        <form onSubmit={submit} className="space-y-4">
          {action === "index" && <>
            <div className="space-y-2">
              <Label htmlFor="workspace-select">Workspace</Label>
              <Select value={workspaceId} onValueChange={setWorkspaceId} disabled={busy}>
                <SelectTrigger id="workspace-select" className="w-full"><SelectValue /></SelectTrigger>
                <SelectContent>{catalog?.workspaces.map((item) => <SelectItem key={item.id} value={item.id}>{item.name} ({item.code})</SelectItem>)}</SelectContent>
              </Select>
            </div>
            <div className="space-y-2"><Label htmlFor="index-key">Short key</Label><Input id="index-key" name="shortKey" maxLength={20} required disabled={busy} /></div>
          </>}
          {action === "folder" && <div className="space-y-2"><Label htmlFor="folder-name">Folder name</Label><Input id="folder-name" name="name" required disabled={busy} /></div>}
          {action === "upload" && <>
            <div className="space-y-2">
              <Label htmlFor="upload-folder">Folder</Label>
              <Select value={uploadFolder} onValueChange={setUploadFolder} disabled={busy}>
                <SelectTrigger id="upload-folder" className="w-full"><SelectValue /></SelectTrigger>
                <SelectContent>{folders.map((item) => <SelectItem key={item.id} value={item.id}>{item.name}</SelectItem>)}</SelectContent>
              </Select>
            </div>
            <div className="space-y-2">
              <Label htmlFor="markdown-file">{droppedFile ? "Replace dropped file (optional)" : "Markdown file"}</Label>
              {droppedFile && <p className="break-all text-sm text-muted-foreground">{droppedFile.name}</p>}
              <Input id="markdown-file" type="file" name="file" accept=".md" required={!droppedFile} disabled={busy} />
            </div>
          </>}
          {action === "index" && <>
            <div className="space-y-2"><Label htmlFor="document-title">Title</Label>
              <Input id="document-title" name="title" required disabled={busy} /></div>
            <div className="space-y-2"><Label htmlFor="document-description">Description (optional)</Label>
              <Textarea id="document-description" name="description" disabled={busy} /></div>
          </>}
          {actionError && <Alert variant="destructive" role="alert"><AlertDescription>{actionError}</AlertDescription></Alert>}
          <DialogFooter>
            <Button type="button" variant="outline" disabled={busy} onClick={() => setAction(undefined)}>Cancel</Button>
            <Button type="submit" disabled={busy}>{busy ? "Saving…" : actionTitle}</Button>
          </DialogFooter>
        </form>
      </DialogContent>
    </Dialog>
  </>
}

function IndexView() {
  const [projectKey, setProjectKey] = useState<string>()
  const [hostTheme, setHostTheme] = useState<Theme>()
  const { app, isConnected, error } = useApp({
    appInfo: { name: "epic-index", title: "Epic Index", version: "1.0.0" },
    capabilities: {},
    strict: true,
    onAppCreated: (app) => {
      function readProject(value: unknown) {
        if (typeof value === "string" && value.trim()) setProjectKey(value.trim())
      }
      app.addEventListener("toolinput", (input) => readProject(input.arguments?.projectKey))
      app.addEventListener("toolresult", ({ structuredContent }) => {
        if (structuredContent && typeof structuredContent === "object" && "projectKey" in structuredContent)
          readProject(structuredContent.projectKey)
      })
    },
  })
  const gateway = useMemo(() => app && isConnected ? createIndexGateway(app) : null, [app, isConnected])
  const renderDiagram = useMemo(() => app && isConnected ? createIndexDiagramRenderer(app) : undefined, [app, isConnected])

  useEffect(() => {
    if (!app || !isConnected) return
    function applyContext(context?: McpUiHostContext) {
      if (context?.theme) setHostTheme(context.theme)
      if (context?.styles?.variables) applyHostStyleVariables(context.styles.variables)
    }
    applyContext(app.getHostContext())
    app.addEventListener("hostcontextchanged", applyContext)
    return () => app.removeEventListener("hostcontextchanged", applyContext)
  }, [app, isConnected])

  if (error) return <p className="p-6" role="alert">Could not connect to Epic Index. {error.message}</p>
  if (!gateway) return <p className="p-6" role="status">Connecting to Epic Index…</p>
  return <ThemeProvider hostTheme={hostTheme}>
    <IndexDiagramRenderer.Provider value={renderDiagram}>
      <IndexLinkOpener.Provider value={gateway.openExternalLink}>
      <IndexApp key={projectKey} gateway={gateway} projectKey={projectKey} />
      </IndexLinkOpener.Provider>
    </IndexDiagramRenderer.Provider>
  </ThemeProvider>
}

initializeTheme()
createRoot(document.getElementById("root")!).render(window.parent === window
  ? <p className="p-6">Open Epic Index from an MCP Apps host using index_open.</p>
  : <IndexView />)
