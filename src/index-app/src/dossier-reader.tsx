import { useEffect, useMemo, useState, type ReactNode } from "react"
import { FileText, Pencil } from "lucide-react"
import { Alert, AlertDescription } from "@epic/web-ui/components/alert"
import { Button } from "@epic/web-ui/components/button"
import { ThemeSwitch } from "@epic/web-ui/components/theme-switch"

import { DossierActivity } from "./dossier-activity"
import { dossierPagesByParent, type DossierLink, type DossierPage, type DossierRead, type DossierScope, type DossierSource } from "./dossier-model"
import { DossierNavigation, type DossierSection } from "./dossier-navigation"
import { DossierUpload, type DossierUploadDraft } from "./dossier-upload"
import type { IndexGateway } from "./gateway"
import type { IndexDocument, IndexFolder } from "./index-navigation"
import { IndexLayout, type WorkspaceNavigation } from "./index-layout"
import { IndexMarkdown as Markdown, UploadedMarkdown } from "./index-markdown"

type ContentTarget = { kind: "page"; link: DossierLink } | { kind: "source"; source: DossierSource }
type Target = ContentTarget | { kind: "activity" | "uploads" }

export function DossierReader({ view, indexTitle, workspaceNavigation, scope, folders, documents, gateway, busy, error, sourceFeedback, upload, onUploadChange, onHome, onBack, onEdit, onNewPage, onUploaded }: {
  view: DossierRead
  indexTitle: string
  workspaceNavigation: WorkspaceNavigation
  scope: DossierScope
  folders: IndexFolder[]
  documents: IndexDocument[]
  gateway: IndexGateway
  busy: boolean
  error: string
  sourceFeedback?: ReactNode
  upload?: DossierUploadDraft
  onUploadChange: (draft: DossierUploadDraft | undefined) => void
  onHome: () => void
  onBack: () => void
  onEdit: () => void
  onNewPage: (parent: string | null) => void
  onUploaded: () => Promise<void>
}) {
  const [target, setTarget] = useState<Target>()
  const pageGroups = useMemo(() => dossierPagesByParent(view.subpages), [view.subpages])
  const navigationBusy = busy || Boolean(upload?.uploading)
  const selectedPage = target?.kind === "page" ? target.link.pageId : undefined
  const selectedSource = target?.kind === "source" ? target.source.id : undefined
  const folderPage = selectedPage !== undefined && pageGroups.has(selectedPage)
  const selectedSection: DossierSection | undefined = !target ? "overview"
    : target.kind === "page" ? undefined : target.kind === "activity" ? "activity" : "uploads"

  function openSource(id: string) {
    if (navigationBusy) return
    const source = view.sources.find((item) => item.id === id)
    if (source) setTarget({ kind: "source", source })
  }

  function openPage(link: DossierLink) {
    setTarget({ kind: "page", link })
  }

  const sidebar = <DossierNavigation pages={view.subpages} selectedSection={selectedSection} selectedPage={selectedPage}
    disabled={navigationBusy} onSection={(section) => setTarget(section === "overview" ? undefined : { kind: section })}
    onPage={openPage} onNewPage={() => onNewPage(selectedPage ?? null)} />
  const uploadBox = <DossierUpload scope={scope} folders={folders} gateway={gateway}
    needsSummary={!view.executiveSummary.trim()} disabled={busy} pending={upload}
    onPendingChange={onUploadChange} onUploaded={onUploaded} />

  return <IndexLayout sidebar={sidebar} onHome={navigationBusy ? undefined : onHome}
    workspaceNavigation={{ ...workspaceNavigation, disabled: navigationBusy || workspaceNavigation.disabled }}
    crumbs={[{ title: indexTitle, onSelect: onBack, disabled: navigationBusy }, { title: view.dossier.title }]}
    actions={<>
      <Button type="button" variant="outline" size="sm" disabled={navigationBusy} onClick={onEdit}>
        <Pencil aria-hidden /><span className="sr-only sm:not-sr-only">Edit dossier</span>
      </Button>
      <ThemeSwitch />
    </>}>
    <div className="@container mx-auto max-w-6xl space-y-6 px-5 py-6 sm:px-6">
      <h1 className="sr-only">{view.dossier.title}</h1>
      {error && <Alert variant="destructive" role="alert"><AlertDescription>{error}</AlertDescription></Alert>}
      {sourceFeedback}
      {selectedSection === "activity" ? <DossierActivity scope={scope} gateway={gateway} />
        : selectedSection === "uploads" ? <section aria-labelledby="dossier-uploads-heading" className="space-y-4">
          <h2 id="dossier-uploads-heading" className="text-xl font-semibold">Uploads &amp; sources</h2>
          <div className="grid items-start gap-5 @xl:grid-cols-[minmax(0,1fr)_18rem]">
            <section aria-labelledby="dossier-attached-sources-heading" className="min-w-0 space-y-3 rounded-xl border bg-card p-4 text-card-foreground">
              <h3 id="dossier-attached-sources-heading" className="font-semibold">Attached sources</h3>
              {view.sources.length > 0 ? <ul className="space-y-1">{view.sources.map((source) => <li key={source.id}>
                <Button type="button" variant={selectedSource === source.id ? "secondary" : "ghost"}
                  className="h-auto min-h-9 w-full justify-start px-2 text-start whitespace-normal"
                  aria-current={selectedSource === source.id ? "true" : undefined}
                  disabled={navigationBusy} onClick={() => openSource(source.id)}>
                  <FileText aria-hidden /><span className="min-w-0 wrap-anywhere">{source.originalFileName}</span>
                </Button>
              </li>)}</ul> : <p className="text-sm text-muted-foreground">No sources attached yet.</p>}
            </section>
            {uploadBox}
          </div>
          {target?.kind === "source" && <DossierTarget key={view.dossier.revisionId + "/" + selectedSource}
            target={target} scope={scope} revisionId={view.dossier.revisionId} gateway={gateway} onSource={openSource} />}
        </section>
        : target?.kind === "page" ? <>
          {folderPage && <>
            <h2 className="wrap-anywhere text-xl font-semibold">{target.link.title}</h2>
            <section aria-labelledby="dossier-input-sources-heading" className="space-y-3 rounded-xl border bg-card p-4 text-card-foreground sm:p-5">
              <h3 id="dossier-input-sources-heading" className="font-semibold">Input sources</h3>
              <p className="text-sm text-muted-foreground">Files attached to this dossier revision.</p>
              <DossierSourceTable sources={view.sources} documents={documents} folders={folders}
                disabled={navigationBusy} onSource={openSource} />
            </section>
            <section aria-labelledby="dossier-contents-heading" className="space-y-3 rounded-xl border bg-card p-4 text-card-foreground sm:p-5">
              <h3 id="dossier-contents-heading" className="font-semibold">Table of contents</h3>
              <DossierContents pages={pageGroups} parent={target.link.pageId} disabled={navigationBusy} onPage={openPage} />
            </section>
          </>}
          {(!folderPage || target.link.hasContent !== false) && <DossierTarget key={view.dossier.revisionId + "/" + selectedPage}
            target={target} scope={scope} revisionId={view.dossier.revisionId} gateway={gateway}
            onSource={openSource} hideTitle={folderPage} />}
        </>
        : <>
          <div className="grid items-start gap-5 @xl:grid-cols-[18rem_minmax(0,1fr)]">
            {uploadBox}
            <section aria-label="Dossier overview" className="min-w-0 space-y-4 rounded-xl border bg-card p-4 text-card-foreground sm:p-5">
              <div className="space-y-2">
                <h2 className="font-semibold">Description</h2>
                <p className="whitespace-pre-wrap wrap-anywhere text-sm text-muted-foreground">{view.dossier.description || "No description provided."}</p>
              </div>
              <div className="space-y-2 border-t pt-4">
                <h2 className="font-semibold">Executive summary</h2>
                <Markdown markdown={view.executiveSummary} emptyMessage="Add the required executive summary when editing this dossier or uploading its first source." />
              </div>
            </section>
          </div>
          <AuthoredPage page={view.mainPage} onSource={openSource} />
        </>}
    </div>
  </IndexLayout>
}

function DossierContents({ pages, parent, disabled, onPage }: {
  pages: Map<string | null, DossierLink[]>
  parent: string
  disabled: boolean
  onPage: (page: DossierLink) => void
}) {
  const children = pages.get(parent)
  if (!children?.length) return null

  return <ol className="list-decimal space-y-1 ps-5 text-sm marker:text-muted-foreground">
    {children.map((page) => <li key={page.pageId}>
      <Button type="button" variant="link" disabled={disabled} onClick={() => onPage(page)}
        className="h-auto justify-start px-1 py-1 text-start whitespace-normal wrap-anywhere">{page.title}</Button>
      <DossierContents pages={pages} parent={page.pageId} disabled={disabled} onPage={onPage} />
    </li>)}
  </ol>
}

function DossierSourceTable({ sources, documents, folders, disabled, onSource }: {
  sources: DossierSource[]
  documents: IndexDocument[]
  folders: IndexFolder[]
  disabled: boolean
  onSource: (id: string) => void
}) {
  if (!sources.length) return <p className="text-sm text-muted-foreground">No sources attached yet.</p>
  const documentsById = new Map(documents.map((document) => [document.id, document]))
  const foldersById = new Map(folders.map((folder) => [folder.id, folder.name]))
  const formatBytes = new Intl.NumberFormat(undefined, { style: "unit", unit: "byte", unitDisplay: "long" })

  return <div className="overflow-x-auto rounded-md border">
    <table aria-label="Attached source metadata" className="w-full min-w-80 text-sm">
      <thead className="border-b bg-muted/50 text-start">
        <tr>
          <th scope="col" className="px-3 py-2 text-start font-medium">Document</th>
          <th scope="col" className="px-3 py-2 text-start font-medium">Size</th>
          <th scope="col" className="px-3 py-2 text-start font-medium">SHA-256</th>
        </tr>
      </thead>
      <tbody className="divide-y">
        {sources.map((source) => {
          const document = documentsById.get(source.id)
          const title = document?.title || source.originalFileName
          const folder = document && foldersById.get(document.folderId)
          return <tr key={source.id}>
            <td className="min-w-32 space-y-1 p-3 align-top">
              <Button type="button" variant="link" className="h-auto px-0 text-start whitespace-normal wrap-anywhere"
                disabled={disabled} onClick={() => onSource(source.id)}>{title}</Button>
              {title !== source.originalFileName && <p className="wrap-anywhere text-xs text-muted-foreground">{source.originalFileName}</p>}
              {folder && <p className="wrap-anywhere text-xs text-muted-foreground">{folder}</p>}
              {document?.description && <p className="wrap-anywhere text-xs text-muted-foreground">{document.description}</p>}
            </td>
            <td className="p-3 align-top whitespace-nowrap">{formatBytes.format(source.size)}</td>
            <td className="p-3 align-top"><code className="wrap-anywhere text-xs text-muted-foreground">{source.digest}</code></td>
          </tr>
        })}
      </tbody>
    </table>
  </div>
}

function AuthoredPage({ page, onSource, hideTitle }: { page: DossierPage; onSource: (id: string) => void; hideTitle?: boolean }) {
  return <article className="space-y-4">
    {!hideTitle && <h2 className="wrap-anywhere text-lg font-semibold">{page.title}</h2>}
    <Markdown markdown={page.markdown} emptyMessage="This page is empty." />
    {page.statements.some((statement) => statement.sources.length > 0) && <details className="space-y-3 rounded-lg border p-4">
      <summary className="cursor-pointer font-semibold">Cited evidence</summary>
      {page.statements.flatMap((statement) => statement.sources.map((source, index) =>
        <div key={statement.revisionId + "/" + index} className="space-y-1 text-sm">
          {source.documentId ? <Button type="button" variant="link" className="h-auto whitespace-normal px-0 text-left"
            onClick={() => onSource(source.documentId!)}>{source.title}</Button>
            : <p className="wrap-anywhere font-medium">{source.title} ({source.locator})</p>}
          {source.passageLocation && <p className="text-xs text-muted-foreground">{source.passageLocation}</p>}
          <blockquote className="whitespace-pre-wrap wrap-anywhere border-l-2 pl-3 text-muted-foreground">{source.exactPassage}</blockquote>
        </div>))}
    </details>}
  </article>
}

function DossierTarget({ target, scope, revisionId, gateway, onSource, hideTitle }: {
  target: ContentTarget
  scope: DossierScope
  revisionId: string
  gateway: IndexGateway
  onSource: (id: string) => void
  hideTitle?: boolean
}) {
  const { workspaceId, shortKey, dossierId } = scope
  const { call } = gateway
  const pageId = target.kind === "page" ? target.link.pageId : undefined
  const documentId = target.kind === "source" ? target.source.id : undefined
  const [page, setPage] = useState<DossierPage>()
  const [markdown, setMarkdown] = useState<string>()
  const [error, setError] = useState("")
  const [attempt, setAttempt] = useState(0)

  // biome-ignore lint/correctness/useExhaustiveDependencies(attempt): Retry reloads the same page or source.
  useEffect(() => {
    const abort = new AbortController()
    const args = { workspaceId, shortKey, dossierId, revisionId }
    function fail(failure: unknown) { if (!abort.signal.aborted) setError(failure instanceof Error ? failure.message : "Could not load dossier content.") }
    setError("")
    if (pageId) void call("dossierPage", { ...args, pageId }, abort.signal)
      .then((result) => { if (!abort.signal.aborted) setPage(result) }, fail)
    else if (documentId) void call("dossierSource", { ...args, documentId }, abort.signal)
      .then((result) => { if (!abort.signal.aborted) setMarkdown(result.markdown) }, fail)
    return () => abort.abort()
  }, [call, workspaceId, shortKey, dossierId, revisionId, pageId, documentId, attempt])

  if (error) return <div className="space-y-3">
    <Alert variant="destructive" role="alert"><AlertDescription>{error}</AlertDescription></Alert>
    <Button type="button" variant="outline" size="sm" onClick={() => setAttempt((value) => value + 1)}>Try again</Button>
  </div>
  if (page) return <AuthoredPage page={page} onSource={onSource} hideTitle={hideTitle} />
  if (target.kind === "source" && markdown !== undefined) return <article className="space-y-4">
    <h2 className="wrap-anywhere text-lg font-semibold">{target.source.originalFileName}</h2>
    <UploadedMarkdown markdown={markdown} emptyMessage="This source is empty." />
  </article>
  return <p role="status" className="text-sm text-muted-foreground">Loading dossier content…</p>
}
