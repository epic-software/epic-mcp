import { useEffect, useEffectEvent, useMemo, useState, type FormEvent } from "react"
import { createRoot } from "react-dom/client"
import { ChevronRight, FileText, Folder, Plus, Upload } from "lucide-react"
import DOMPurify from "dompurify"
import { marked } from "marked"

import { Alert, AlertDescription } from "@/components/ui/alert"
import { Button } from "@/components/ui/button"
import { Collapsible, CollapsibleContent, CollapsibleTrigger } from "@/components/ui/collapsible"
import { Dialog, DialogContent, DialogDescription, DialogFooter, DialogHeader, DialogTitle } from "@/components/ui/dialog"
import { Input } from "@/components/ui/input"
import { Label } from "@/components/ui/label"
import { Select, SelectContent, SelectItem, SelectTrigger, SelectValue } from "@/components/ui/select"
import { Textarea } from "@/components/ui/textarea"

import { highlightCode } from "@/lib/code-highlighting"

import { callIndex, encodeFile } from "./bridge"
import "./index.css"

type Workspace = { id: string; name: string; code: string }
type KnowledgeIndex = { workspaceId: string; shortKey: string; title: string; description: string }
type IndexFolder = { id: string; workspaceId: string; indexKey: string; name: string }
type IndexDocument = { id: string; folderId: string; title: string; description: string; originalFileName: string }
type Catalog = { workspaces: Workspace[]; indexes: KnowledgeIndex[]; folders: IndexFolder[]; documents: IndexDocument[] }
type Action = "index" | "folder" | "upload"

function indexKey(index: KnowledgeIndex) {
  return index.workspaceId + "/" + index.shortKey
}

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

function DocumentReader({ index, document }: { index: KnowledgeIndex; document: IndexDocument }) {
  const [markdown, setMarkdown] = useState<string>()
  const [error, setError] = useState("")

  useEffect(() => {
    let active = true
    void callIndex<{ markdown: string }>("read", {
      workspaceId: index.workspaceId, shortKey: index.shortKey, documentId: document.id,
    }).then((result) => {
      if (active) setMarkdown(result.markdown)
    }).catch((failure: unknown) => {
      if (active) setError(errorMessage(failure))
    })
    return () => { active = false }
  }, [index.workspaceId, index.shortKey, document.id])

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

function IndexApp() {
  const [catalog, setCatalog] = useState<Catalog>()
  const [selectedIndex, setSelectedIndex] = useState("")
  const [selectedDocument, setSelectedDocument] = useState("")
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
    let active = true
    void callIndex<Catalog>("catalog").then((result) => {
      if (active) setCatalog(result)
    }).catch((error: unknown) => {
      if (active) setLoadError(errorMessage(error))
    })
    return () => { active = false }
  }, [])

  const indexes = catalog?.indexes ?? []
  const index = indexes.length === 1 ? indexes[0] : indexes.find((item) => indexKey(item) === selectedIndex)
  const folders = catalog?.folders.filter((item) => item.workspaceId === index?.workspaceId && item.indexKey === index?.shortKey) ?? []
  const documents = catalog?.documents.filter((item) => folders.some((folder) => folder.id === item.folderId)) ?? []
  const activeDocument = documents.find((item) => item.id === selectedDocument)
    ?? folders.map((folder) => documents.find((item) => item.folderId === folder.id)).find(Boolean)

  const workspaceName = catalog?.workspaces.find((item) => item.id === index?.workspaceId)?.name
  useEffect(() => {
    const trail = index && workspaceName ? [workspaceName, index.title] : []
    if (activeDocument && trail.length) trail.push(activeDocument.title)
    window.parent.postMessage({ type: "epic-index-trail", trail }, "*")
  }, [workspaceName, index, activeDocument])

  function openAction(next: Action, file?: File) {
    setUploadNotice("")
    setActionError("")
    setDropError("")
    setDroppedFile(file)
    setWorkspaceId(index?.workspaceId ?? catalog?.workspaces[0]?.id ?? "")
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
      const { requestId, delivery } = await callIndex<{ requestId: string; delivery: "accepted" | "unknown" | "rejected" }>(
        "requestSummary", { ...target, suggestTitle: suggestTitle ?? false },
      )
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

  const toolbarAction = useEffectEvent((operation: unknown) => {
    if (!index || action || busy || summarizing) return
    if (operation === "folder") openAction("folder")
    if (operation === "upload" && folders.length) openAction("upload")
    if (operation === "summarize" && activeDocument) void summarizeDocument(index, activeDocument)
  })

  useEffect(() => {
    function receive(event: MessageEvent) {
      if (event.source === window.parent && event.data?.type === "epic-index-action") toolbarAction(event.data.action)
    }
    window.addEventListener("message", receive)
    return () => window.removeEventListener("message", receive)
  }, [])

  const canCreateFolder = Boolean(index)
  const canUpload = folders.length > 0
  const canSummarize = Boolean(activeDocument)
  const toolbarBusy = busy || summarizing || Boolean(action)
  useEffect(() => {
    window.parent.postMessage({ type: "epic-index-actions", folder: canCreateFolder, upload: canUpload,
      summarize: canSummarize, busy: toolbarBusy, summarizing }, "*")
  }, [canCreateFolder, canUpload, canSummarize, toolbarBusy, summarizing])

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
        setSelectedIndex(indexKey(saved))
        setSelectedDocument("")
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
        setSelectedDocument(saved.id)
        void summarizeDocument(index, saved, !authoredTitle)
      }
      setAction(undefined)
    } catch (error) {
      setActionError(errorMessage(error))
    } finally {
      setBusy(false)
    }
  }

  const actionTitle = action === "index" ? "Create index" : action === "folder" ? "Create folder" : "Upload Markdown"

  return <div className="grid min-h-dvh bg-background text-foreground md:grid-cols-[minmax(0,1fr)_minmax(15rem,21rem)]">
    <main className="order-2 min-w-0 md:order-1">
      <div className="mx-auto max-w-4xl px-5 py-6 sm:px-8">
        {uploadNotice && <p role="status" className="mb-4 text-sm text-muted-foreground">{uploadNotice}</p>}
        {loadError ? <Alert variant="destructive"><AlertDescription>{loadError}</AlertDescription></Alert>
          : !catalog ? <p role="status" className="text-sm text-muted-foreground">Loading Index…</p>
          : index && activeDocument ? <DocumentReader key={indexKey(index) + "/" + activeDocument.id} index={index} document={activeDocument} />
          : <div className="rounded-xl border border-dashed bg-card px-6 py-12 text-center">
            <FileText className="mx-auto mb-3 size-7 text-muted-foreground" aria-hidden />
            <h1 className="text-lg font-semibold">{index?.title ?? "Knowledge Index"}</h1>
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
        {indexes.length > 1 ? <Select value={index ? indexKey(index) : ""} onValueChange={(value) => {
          setSelectedIndex(value)
          setSelectedDocument("")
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
                    onClick={() => setSelectedDocument(item.id)}>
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

createRoot(document.getElementById("root")!).render(<IndexApp />)
