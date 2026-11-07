import { useEffect, useMemo, useState, type FormEvent } from "react"
import { createRoot } from "react-dom/client"
import { applyHostStyleVariables, type McpUiHostContext } from "@modelcontextprotocol/ext-apps"
import { useApp } from "@modelcontextprotocol/ext-apps/react"
import { ChevronRight, FileText, Folder, Plus, Upload } from "lucide-react"
import DOMPurify from "dompurify"
import { marked } from "marked"

import { Alert, AlertDescription } from "@epic/web-ui/components/alert"
import { Button } from "@epic/web-ui/components/button"
import { Collapsible, CollapsibleContent, CollapsibleTrigger } from "@epic/web-ui/components/collapsible"
import { Dialog, DialogContent, DialogDescription, DialogFooter, DialogHeader, DialogTitle } from "@epic/web-ui/components/dialog"
import { Input } from "@epic/web-ui/components/input"
import { Label } from "@epic/web-ui/components/label"
import { Select, SelectContent, SelectItem, SelectTrigger, SelectValue } from "@epic/web-ui/components/select"
import { Textarea } from "@epic/web-ui/components/textarea"

import { highlightCode } from "@epic/web-ui/code-highlighting"
import { indexDestination, indexKey, indexView, type IndexCatalog, type IndexDestination, type IndexDocument, type IndexFolder, type IndexLocation, type KnowledgeIndex } from "./index-navigation"

import { createIndexGateway, encodeFile, type IndexGateway } from "./gateway"
import "./index.css"

type Action = "index" | "folder" | "upload"

function cleanMarkdown(markdown: string) {
  return markdown.replace(/\uE200cite(?:\uE202[\w.-]+)+\uE201/g, "")
}

const renderer = new marked.Renderer()
renderer.code = ({ text, lang }) => {
  const language = lang?.trim().split(/\s+/, 1)[0] ?? ""
  const tokens = highlightCode("." + language, language, text.split("\n"))
  const code = tokens.map((line) => line.map(({ text, className }) => {
    const escaped = text.replace(/&/g, "&amp;").replace(/</g, "&lt;").replace(/>/g, "&gt;")
    return className ? `<span class="${className}">${escaped}</span>` : escaped
  }).join("")).join("\n")
  return `<pre class="epic-source-code"><code>${code}\n</code></pre>\n`
}

DOMPurify.addHook("uponSanitizeAttribute", (_node, attribute) => {
  if (attribute.attrName === "class") {
    attribute.attrValue = attribute.attrValue.split(/\s+/)
      .filter((name) => /^(epic-source-code|hljs-[\w-]+)$/.test(name)).join(" ")
  }
})

function documentTitle(markdown: string) {
  const frontMatter = /^---[ \t]*\r?\n([\s\S]*?)\r?\n---[ \t]*(?:\r?\n|$)/.exec(markdown)
  const title = frontMatter?.[1].match(/^title:[ \t]*(.+)$/m)?.[1].trim()
  if (title) return title.replace(/^(["'])(.*)\1$/, "$2")
  const body = frontMatter ? markdown.slice(frontMatter[0].length) : markdown
  for (const token of marked.lexer(body)) {
    if (token.type === "heading" && token.depth === 1 && token.text.trim()) return token.text.trim()
  }
}

function validateFile(file: File) {
  if (!file.name.toLowerCase().endsWith(".md")) throw new Error("Choose a Markdown file ending in .md.")
  if (file.size > 10 * 1024 * 1024) throw new Error("Markdown uploads are limited to 10 MiB.")
}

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

  const html = useMemo(() => markdown === undefined ? "" : DOMPurify.sanitize(marked.parse(cleanMarkdown(markdown), { async: false, renderer }), {
    ALLOWED_TAGS: ["a", "blockquote", "br", "code", "del", "em", "h1", "h2", "h3", "h4", "h5", "h6", "hr",
      "li", "ol", "p", "pre", "span", "strong", "table", "tbody", "td", "th", "thead", "tr", "ul"],
    ALLOWED_ATTR: ["href", "title", "align", "start", "class"],
    ALLOW_DATA_ATTR: false,
  }), [markdown])

  return <article aria-label={document.title}>
    <header className="mb-7 border-b pb-4">
      <h1 className="text-2xl font-semibold tracking-tight">{document.title}</h1>
      <p className="mt-1 flex items-center gap-2 text-xs text-muted-foreground"><FileText className="size-4" aria-hidden />{document.originalFileName}</p>
    </header>
    {error ? <Alert variant="destructive"><AlertDescription>{error}</AlertDescription></Alert>
      : markdown === undefined ? <p role="status" className="text-sm text-muted-foreground">Loading Markdown…</p>
      : !html ? <p className="text-sm text-muted-foreground">This document is empty.</p>
      : <div className="markdown-content" dangerouslySetInnerHTML={{ __html: html }} />}
  </article>
}

function IndexApp({ gateway }: { gateway: IndexGateway }) {
  const { call: callIndex } = gateway
  const [catalog, setCatalog] = useState<IndexCatalog>()
  const [location, setLocation] = useState<IndexLocation>({ view: "home" })
  const [action, setAction] = useState<Action>()
  const [workspaceId, setWorkspaceId] = useState("")
  const [uploadFolder, setUploadFolder] = useState("")
  const [droppedFile, setDroppedFile] = useState<File>()
  const [dragging, setDragging] = useState(false)
  const [dropError, setDropError] = useState("")
  const [busy, setBusy] = useState(false)
  const [summarizing, setSummarizing] = useState(false)
  const [actionError, setActionError] = useState("")
  const [uploadNotice, setUploadNotice] = useState("")
  const [loadError, setLoadError] = useState("")

  useEffect(() => {
    const abort = new AbortController()
    void callIndex<IndexCatalog>("catalog", {}, abort.signal).then((result) => {
      if (!abort.signal.aborted) setCatalog(result)
    }).catch((error: unknown) => {
      if (!abort.signal.aborted) setLoadError(errorMessage(error))
    })
    return () => abort.abort()
  }, [callIndex])

  const { indexes, index, workspace, folders, documents, activeDocument, trail } = useMemo(() => indexView(catalog, location), [catalog, location])

  function openAction(next: Action, file?: File) {
    setUploadNotice("")
    setActionError("")
    setDropError("")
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

  function navigate(destination: IndexDestination) {
    if (busy) return
    const next = indexDestination(destination, index)
    if (!next) return
    setAction(undefined)
    setDroppedFile(undefined)
    setDropError("")
    setLocation(next)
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
        setLocation({ view: "index", key: indexKey(saved) })
      } else if (index && action === "folder") {
        const saved = await callIndex<IndexFolder>("createFolder", {
          workspaceId: index.workspaceId, shortKey: index.shortKey, name: field("name"),
        })
        setCatalog((current) => current && { ...current, folders: [...current.folders, saved] })
      } else if (index) {
        const picked = fields.get("file")
        const file = picked instanceof File && picked.name ? picked : droppedFile
        if (!file) throw new Error("Choose a Markdown file.")
        validateFile(file)
        const markdown = new TextDecoder("utf-8", { fatal: true }).decode(await file.arrayBuffer())
        const authoredTitle = documentTitle(cleanMarkdown(markdown))
        const saved = await callIndex<IndexDocument>("upload", {
          workspaceId: index.workspaceId, shortKey: index.shortKey, folderId: uploadFolder,
          fileName: file.name, contentBase64: await encodeFile(file), title: authoredTitle ?? null, description: "",
        })
        setCatalog((current) => current && { ...current, documents: [...current.documents, saved] })
        setLocation({ view: "index", key: indexKey(index), documentId: saved.id })
        if (gateway.canMessage) void summarizeDocument(index, saved, !authoredTitle)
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

  return <div className="grid min-h-dvh grid-rows-[auto_auto_1fr] bg-background text-foreground md:grid-cols-[minmax(0,1fr)_minmax(15rem,21rem)] md:grid-rows-[auto_1fr]">
    <header className="flex flex-wrap items-center justify-between gap-2 border-b px-5 py-3 md:col-span-2">
      <nav aria-label="Index breadcrumb" className="flex flex-wrap items-center gap-1">
        {trail.length === 0 ? <span className="font-semibold">Epic Index</span> : trail.map(({ title, destination }, position) =>
          <span key={position} className="flex items-center gap-1">
            {position > 0 && <ChevronRight className="size-3 text-muted-foreground" aria-hidden />}
            {destination ? <Button variant="ghost" size="sm" disabled={busy} onClick={() => navigate(destination)}>{title}</Button>
              : <span aria-current="page" className="font-semibold">{title}</span>}
          </span>)}
      </nav>
      {index && <div className="flex flex-wrap items-center gap-2">
        <Button variant="outline" size="sm" disabled={toolbarBusy} onClick={() => openAction("folder")}>New folder</Button>
        <Button size="sm" disabled={toolbarBusy || !folders.length} onClick={() => openAction("upload")}>Upload</Button>
        {activeDocument && gateway.canMessage && <Button variant="outline" size="sm" disabled={toolbarBusy}
          onClick={() => void summarizeDocument(index, activeDocument)}>{summarizing ? "Summarizing…" : "Summarize"}</Button>}
      </div>}
    </header>
    <main className="order-2 min-w-0 md:order-1">
      <div className="mx-auto max-w-4xl px-5 py-6 sm:px-8">
        {uploadNotice && <p role="status" className="mb-4 text-sm text-muted-foreground">{uploadNotice}</p>}
        {loadError ? <Alert variant="destructive"><AlertDescription>{loadError}</AlertDescription></Alert>
          : !catalog ? <p role="status" className="text-sm text-muted-foreground">Loading Index…</p>
          : index && activeDocument ? <DocumentReader key={indexKey(index) + "/" + activeDocument.id} index={index} document={activeDocument} gateway={gateway} />
          : <div className="rounded-xl border border-dashed bg-card px-6 py-12 text-center">
            <FileText className="mx-auto mb-3 size-7 text-muted-foreground" aria-hidden />
            <h1 className="text-lg font-semibold">{index?.title ?? workspace?.name ?? "Knowledge Index"}</h1>
            {index?.description && <p className="mt-2 text-sm text-muted-foreground">{index.description}</p>}
            {index && folders.length > 0 ? <>
              <Button type="button" variant="outline" data-dragging={dragging}
                className="mt-5 h-auto w-full max-w-md flex-col gap-2 whitespace-normal border-2 border-dashed px-4 py-8 data-[dragging=true]:border-primary data-[dragging=true]:bg-accent"
                onClick={() => openAction("upload")}
                onDragOver={(event) => {
                  if (!event.dataTransfer.types.includes("Files")) return
                  event.preventDefault()
                  event.dataTransfer.dropEffect = "copy"
                  setDragging(true)
                }}
                onDragLeave={() => setDragging(false)}
                onDrop={(event) => {
                  event.preventDefault()
                  setDragging(false)
                  const files = event.dataTransfer.files
                  if (files.length !== 1) {
                    setDropError("Drop one Markdown file at a time.")
                    return
                  }
                  try {
                    validateFile(files[0])
                    openAction("upload", files[0])
                  } catch (error) {
                    setDropError(errorMessage(error))
                  }
                }}>
                <Upload className="size-6" aria-hidden />
                <span className="pointer-events-none">Drop a Markdown file here or click to browse</span>
                <span className="pointer-events-none text-xs font-normal text-muted-foreground">.md files up to 10 MiB</span>
              </Button>
              {dropError && <p role="alert" className="mt-2 text-sm text-destructive">{dropError}</p>}
            </> : <p className="mt-2 text-sm text-muted-foreground">{index
              ? "Create a folder to start uploading Markdown."
              : indexes.length ? "Choose an index in the file explorer."
              : catalog.workspaces.length ? "Create an index to organize your Markdown files." : "Register an Epic workspace before creating an index."}</p>}
          </div>}
      </div>
    </main>
    <aside aria-label="File explorer" className="order-1 min-w-0 border-b bg-sidebar text-sidebar-foreground md:order-2 md:border-b-0 md:border-l">
      <div className="space-y-4 p-4">
        <div className="flex items-center justify-between gap-2">
          <h2 className="font-semibold text-foreground">File explorer</h2>
          <Button variant="ghost" size="icon-sm" aria-label="Create index" title="Create index" disabled={!catalog?.workspaces.length}
            onClick={() => openAction("index")}><Plus aria-hidden /></Button>
        </div>
        {indexes.length > 1 || (!index && indexes.length > 0) ? <Select value={index ? indexKey(index) : ""} onValueChange={(key) => {
          setDropError("")
          setLocation({ view: "index", key })
        }}>
          <SelectTrigger className="w-full bg-background" aria-label="Knowledge index"><SelectValue placeholder="Choose an index" /></SelectTrigger>
          <SelectContent>{indexes.map((item) => <SelectItem key={indexKey(item)} value={indexKey(item)}>
            {item.title} ({catalog?.workspaces.find((workspace) => workspace.id === item.workspaceId)?.code})
          </SelectItem>)}</SelectContent>
        </Select> : index && <div className="rounded-md border bg-background px-3 py-2 text-sm font-medium">{index.title}</div>}
        {index && <>
          <nav aria-label="Index folders and documents" className="space-y-1">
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
                    onClick={() => setLocation({ view: "index", key: indexKey(index), documentId: item.id })}>
                    <FileText aria-hidden /><span className="truncate">{item.originalFileName}</span>
                  </Button>)}
                {!documents.some((item) => item.folderId === folder.id) &&
                  <p className="px-2 py-1 text-xs text-muted-foreground">No Markdown files</p>}
              </CollapsibleContent>
            </Collapsible>)}
          </nav>
        </>}
      </div>
    </aside>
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
  </div>
}

function IndexView() {
  const { app, isConnected, error } = useApp({
    appInfo: { name: "epic-index", title: "Epic Index", version: "1.0.0" },
    capabilities: {},
    strict: true,
  })
  const gateway = useMemo(() => app && isConnected ? createIndexGateway(app) : null, [app, isConnected])

  useEffect(() => {
    if (!app || !isConnected) return
    function applyContext(context?: McpUiHostContext) {
      if (context?.theme) document.documentElement.classList.toggle("dark", context.theme === "dark")
      if (context?.styles?.variables) applyHostStyleVariables(context.styles.variables)
    }
    applyContext(app.getHostContext())
    app.addEventListener("hostcontextchanged", applyContext)
    return () => app.removeEventListener("hostcontextchanged", applyContext)
  }, [app, isConnected])

  if (error) return <p className="p-6" role="alert">Could not connect to Epic Index. {error.message}</p>
  if (!gateway) return <p className="p-6" role="status">Connecting to Epic Index…</p>
  return <IndexApp gateway={gateway} />
}

createRoot(document.getElementById("root")!).render(window.parent === window
  ? <p className="p-6">Open Epic Index from an MCP Apps host using index_open.</p>
  : <IndexView />)
