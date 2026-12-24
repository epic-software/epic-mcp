import { useRef, useState, type FormEvent } from "react"
import { Alert, AlertDescription } from "@epic/web-ui/components/alert"
import { Button } from "@epic/web-ui/components/button"
import { Dialog, DialogContent, DialogDescription, DialogFooter, DialogHeader, DialogTitle } from "@epic/web-ui/components/dialog"
import { Input } from "@epic/web-ui/components/input"
import { Label } from "@epic/web-ui/components/label"
import { Select, SelectContent, SelectItem, SelectTrigger, SelectValue } from "@epic/web-ui/components/select"
import { Textarea } from "@epic/web-ui/components/textarea"

import type { DossierScope } from "./dossier-model.ts"
import type { IndexGateway, UploadSourceRequest } from "./gateway.ts"
import type { IndexFolder } from "./navigation.ts"
import { MarkdownDropzone, prepareMarkdownUpload } from "./markdown-upload.tsx"
import { attemptUpload } from "./upload-attempt.ts"

type QueuedFile = { file: File; revision: string; request?: UploadSourceRequest }
export type DossierUploadDraft = {
  mode: "drop" | "browse"
  remaining: QueuedFile[]
  folderId: string | null
  summary: string
  started: boolean
  uploading: boolean
  failure?: string
}

function queue(files: File[]) {
  return files.map((file): QueuedFile => ({ file, revision: crypto.randomUUID() }))
}

export function DossierUpload({ scope, folders, gateway, needsSummary, disabled: busy, allowed, pending, onPendingChange, onUploaded, uploadSignal }: {
  scope: DossierScope
  folders: IndexFolder[]
  gateway: IndexGateway
  needsSummary: boolean
  disabled: boolean
  /** The right to add a file can end while files are chosen. The files then stay on screen and cannot be sent. */
  allowed: boolean
  pending?: DossierUploadDraft
  onPendingChange: (draft: DossierUploadDraft | undefined) => void
  onUploaded: () => Promise<void>
  uploadSignal?: AbortSignal
}) {
  const disabled = busy || !allowed
  const [browseOpen, setBrowseOpen] = useState(false)
  const [status, setStatus] = useState("")
  const inFlight = useRef(false)
  const uploading = pending?.uploading ?? false
  const retrying = Boolean(pending?.remaining[0]?.request)

  async function uploadBatch(batch: DossierUploadDraft) {
    const summary = batch.summary.trim() || null
    const editing = gateway.dossierEditing
    if (!editing || disabled || inFlight.current || batch.uploading || !batch.remaining.length
      || (needsSummary && !summary && !batch.remaining[0].request)) return

    inFlight.current = true
    let progress: DossierUploadDraft = { ...batch, started: true, uploading: true, failure: undefined }
    onPendingChange(progress)
    try {
      for (const [position, item] of batch.remaining.entries()) {
        // A file already sent cannot be recalled, but discarded drafts send no further files.
        if (uploadSignal?.aborted) return
        setStatus("Uploading " + item.file.name + "…")
        const remaining = batch.remaining.slice(position + 1)
        const attempt = await attemptUpload(item.request, async () => {
          const upload = await prepareMarkdownUpload(item.file, gateway.maximumUploadBytes)
          return { ...scope, ...upload, uploadRevisionId: item.revision, folderId: batch.folderId, executiveSummary: summary }
        }, request => {
          uploadSignal?.throwIfAborted()
          return editing.uploadSource(request, { signal: uploadSignal })
        })
        if (uploadSignal?.aborted) return
        if (attempt.status === "failed") {
          const failed = attempt.request ? { ...item, request: attempt.request } : { file: item.file, revision: item.revision }
          const detail = attempt.error instanceof Error ? attempt.error.message : "Could not upload this file."
          progress = { ...progress, remaining: [failed, ...remaining], failure: item.file.name + ". " + detail }
          setStatus("")
          onPendingChange(progress)
          break
        }
        progress = { ...progress, remaining }
        onPendingChange(progress)
      }
    } finally {
      try {
        if (!uploadSignal?.aborted) await onUploaded()
      } finally {
        inFlight.current = false
        if (!uploadSignal?.aborted && !progress.remaining.length) {
          onPendingChange(undefined)
          setBrowseOpen(false)
          setStatus("Upload complete.")
        } else if (!uploadSignal?.aborted) {
          onPendingChange({ ...progress, uploading: false })
        }
      }
    }
  }

  function choose(files: File[]) {
    if (disabled || inFlight.current || pending) return
    const draft: DossierUploadDraft = {
      mode: files.length ? "drop" : "browse", remaining: queue(files),
      folderId: null, summary: "", started: false, uploading: false,
    }
    setStatus("")
    if (draft.mode === "drop" && !needsSummary) void uploadBatch(draft)
    else onPendingChange(draft)
    setBrowseOpen(draft.mode === "browse")
  }

  function dismiss() {
    if (uploading) return
    setBrowseOpen(false)
    if (!retrying) onPendingChange(undefined)
  }

  function submit(event: FormEvent<HTMLFormElement>) {
    event.preventDefault()
    if (pending) void uploadBatch(pending)
  }

  const error = pending?.failure && <Alert variant="destructive" role="alert">
    <AlertDescription>{pending.failure}</AlertDescription>
  </Alert>
  const form = pending && <form className="space-y-4" onSubmit={submit}>
    {needsSummary && !retrying && <div className="space-y-2">
      <Label htmlFor="dossier-upload-summary">Executive summary</Label>
      <p id="dossier-upload-summary-help" className="text-sm text-muted-foreground">Epic saves this required summary with the first file.</p>
      <Textarea id="dossier-upload-summary" required disabled={pending.started} value={pending.summary}
        aria-describedby="dossier-upload-summary-help" onChange={(event) => onPendingChange({ ...pending, summary: event.target.value })} />
    </div>}
    {pending.mode === "browse" && <>
      <div className="space-y-2">
        <Label htmlFor="dossier-upload-folder">Source folder</Label>
        <Select value={pending.folderId ?? "default"} onValueChange={(folderId) => onPendingChange({ ...pending, folderId: folderId === "default" ? null : folderId })}
          disabled={pending.started}>
          <SelectTrigger id="dossier-upload-folder" className="w-full"><SelectValue /></SelectTrigger>
          <SelectContent>
            <SelectItem value="default">Dossier sources</SelectItem>
            {folders.filter((item) => item.name.toUpperCase() !== "DOSSIER SOURCES").map((item) =>
              <SelectItem key={item.id} value={item.id}>{item.name}</SelectItem>)}
          </SelectContent>
        </Select>
      </div>
      <div className="space-y-2">
        <Label htmlFor="dossier-upload-files">Markdown files</Label>
        <Input id="dossier-upload-files" type="file" accept=".md" multiple disabled={pending.started}
          onChange={(event) => onPendingChange({ ...pending, remaining: queue(Array.from(event.target.files ?? [])) })} />
      </div>
    </>}
    {pending.remaining.length > 0 && <ul aria-label="Files to upload" className="max-h-32 space-y-1 overflow-auto text-sm">
      {pending.remaining.map(({ file, revision, request }, position) => <li key={revision} className="wrap-anywhere">
        {file.name}
        {position === 0 && pending.failure && !request && <Button type="button" size="sm" variant="ghost" disabled={uploading}
          aria-label={"Remove " + file.name} onClick={() => {
            const remaining = pending.remaining.filter(item => item.revision !== revision)
            onPendingChange(remaining.length ? { ...pending, remaining, failure: undefined } : undefined)
          }}>Remove</Button>}
      </li>)}
    </ul>}
    {error}
    {!allowed && !uploading && <p role="status" className="text-sm">You can no longer add files here.</p>}
    <DialogFooter>
      {(pending.mode === "browse" || !retrying) &&
        <Button type="button" variant="outline" disabled={uploading} onClick={dismiss}>{retrying ? "Pause upload" : "Cancel"}</Button>}
      <Button variant="contrast" type="submit" disabled={disabled || uploading || !pending.remaining.length || (needsSummary && !retrying && !pending.summary.trim())}>
        {uploading ? "Uploading…" : pending.failure ? "Retry upload" : "Upload"}
      </Button>
    </DialogFooter>
  </form>

  return <section aria-label="Upload dossier sources" className="self-start space-y-3 rounded-xl border bg-card p-4 text-card-foreground">
    <h2 className="text-lg font-semibold tracking-tight">Upload documents</h2>
    <p className="text-sm text-muted-foreground">Drop Markdown files to upload to Dossier sources.</p>
    <MarkdownDropzone multiple maximumBytes={gateway.maximumUploadBytes} disabled={disabled || Boolean(pending)} onChoose={choose} />
    {status && <p role="status" className="wrap-anywhere text-sm text-muted-foreground">{status}</p>}
    {pending?.mode === "drop" && !uploading && form}
    {pending?.mode === "browse" && !browseOpen && <>
      {error}
      <Button type="button" variant="outline" disabled={disabled || uploading} onClick={() => setBrowseOpen(true)}>Resume upload</Button>
    </>}
    <Dialog open={pending?.mode === "browse" && browseOpen} onOpenChange={(open) => { if (!open) dismiss() }}>
      <DialogContent className="knowledge-index-dialog-content" showCloseButton={!uploading}>
        <DialogHeader>
          <DialogTitle>Upload dossier documents</DialogTitle>
          <DialogDescription>Each Markdown file is saved and attached as a source when its upload completes.</DialogDescription>
        </DialogHeader>
        {pending?.mode === "browse" && form}
      </DialogContent>
    </Dialog>
  </section>
}
