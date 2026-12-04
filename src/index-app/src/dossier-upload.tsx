import { useRef, useState, type FormEvent } from "react"
import { Alert, AlertDescription } from "@epic/web-ui/components/alert"
import { Button } from "@epic/web-ui/components/button"
import { Dialog, DialogContent, DialogDescription, DialogFooter, DialogHeader, DialogTitle } from "@epic/web-ui/components/dialog"
import { Input } from "@epic/web-ui/components/input"
import { Label } from "@epic/web-ui/components/label"
import { Select, SelectContent, SelectItem, SelectTrigger, SelectValue } from "@epic/web-ui/components/select"
import { Textarea } from "@epic/web-ui/components/textarea"

import type { DossierScope } from "./dossier-model"
import { DossierUploadRejected, type IndexGateway } from "./gateway"
import type { IndexFolder } from "./index-navigation"
import { MarkdownDropzone, prepareMarkdownUpload } from "./markdown-upload"

type UploadRequest = DossierScope & Awaited<ReturnType<typeof prepareMarkdownUpload>> & {
  uploadRevisionId: string
  folderId: string | null
  executiveSummary: string | null
}
type QueuedFile = { file: File; revision: string; request?: UploadRequest }
export type DossierUploadDraft = {
  mode: "drop" | "browse"
  remaining: QueuedFile[]
  folderId: string | null
  summary: string
  started: boolean
  uploading: boolean
  failure?: { message: string; removableRevision?: string }
}

function queue(files: File[]) {
  return files.map((file): QueuedFile => ({ file, revision: crypto.randomUUID() }))
}

export function DossierUpload({ scope, folders, gateway, needsSummary, disabled, pending, onPendingChange, onUploaded }: {
  scope: DossierScope
  folders: IndexFolder[]
  gateway: IndexGateway
  needsSummary: boolean
  disabled: boolean
  pending?: DossierUploadDraft
  onPendingChange: (draft: DossierUploadDraft | undefined) => void
  onUploaded: () => Promise<void>
}) {
  const [browseOpen, setBrowseOpen] = useState(false)
  const [status, setStatus] = useState("")
  const inFlight = useRef(false)
  const uploading = pending?.uploading ?? false
  const retrying = Boolean(pending?.remaining[0]?.request)

  async function uploadBatch(batch: DossierUploadDraft) {
    const summary = batch.summary.trim() || null
    if (disabled || inFlight.current || batch.uploading || !batch.remaining.length
      || (needsSummary && !summary && !batch.remaining[0].request)) return

    inFlight.current = true
    let progress: DossierUploadDraft = { ...batch, started: true, uploading: true, failure: undefined }
    onPendingChange(progress)
    let active = batch.remaining[0]
    let completed = false
    try {
      for (const [position, item] of batch.remaining.entries()) {
        active = item
        setStatus("Uploading " + item.file.name + "…")
        const remaining = batch.remaining.slice(position + 1)
        let request = item.request
        if (!request) {
          const upload = await prepareMarkdownUpload(item.file)
          request = { ...scope, ...upload, uploadRevisionId: item.revision, folderId: batch.folderId, executiveSummary: summary }
          // Store the exact request before dispatch so it survives a navigation or an unreadable reply.
          progress = { ...progress, remaining: [{ ...item, request }, ...remaining] }
          onPendingChange(progress)
        }
        await gateway.call("dossierUpload", request)
        progress = { ...progress, remaining }
        onPendingChange(progress)
      }
      completed = true
    } catch (failure) {
      setStatus("")
      const [failed, ...remaining] = progress.remaining
      // Only a refusal of the initial dispatch can release the file. A prior dispatch may still have committed.
      const refused = !active.request && failure instanceof DossierUploadRejected
      const available: QueuedFile = refused ? { file: failed.file, revision: crypto.randomUUID() } : failed
      progress = { ...progress, remaining: [available, ...remaining], failure: {
        message: active.file.name + ". " + (failure instanceof Error ? failure.message : "Could not upload this file."),
        removableRevision: available.request ? undefined : available.revision,
      } }
      onPendingChange(progress)
    } finally {
      try {
        await onUploaded()
      } finally {
        inFlight.current = false
        if (completed) {
          onPendingChange(undefined)
          setBrowseOpen(false)
          setStatus("Upload complete.")
        } else {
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
    <AlertDescription>{pending.failure.message}</AlertDescription>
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
      {pending.remaining.map(({ file, revision }) => <li key={revision} className="wrap-anywhere">
        {file.name}
        {revision === pending.failure?.removableRevision && <Button type="button" size="sm" variant="ghost" disabled={uploading}
          aria-label={"Remove " + file.name} onClick={() => {
            const remaining = pending.remaining.filter(item => item.revision !== revision)
            onPendingChange(remaining.length ? { ...pending, remaining, failure: undefined } : undefined)
          }}>Remove</Button>}
      </li>)}
    </ul>}
    {error}
    <DialogFooter>
      {(pending.mode === "browse" || !retrying) &&
        <Button type="button" variant="outline" disabled={uploading} onClick={dismiss}>{retrying ? "Pause upload" : "Cancel"}</Button>}
      <Button type="submit" disabled={disabled || uploading || !pending.remaining.length || (needsSummary && !retrying && !pending.summary.trim())}>
        {uploading ? "Uploading…" : pending.failure ? "Retry upload" : "Upload"}
      </Button>
    </DialogFooter>
  </form>

  return <section aria-label="Upload dossier sources" className="self-start space-y-3 rounded-xl border bg-card p-4 text-card-foreground">
    <h2 className="font-semibold">Upload documents</h2>
    <p className="text-sm text-muted-foreground">Drop Markdown files to upload to Dossier sources.</p>
    <MarkdownDropzone multiple disabled={disabled || Boolean(pending)} onChoose={choose} />
    {status && <p role="status" className="wrap-anywhere text-sm text-muted-foreground">{status}</p>}
    {pending?.mode === "drop" && !uploading && form}
    {pending?.mode === "browse" && !browseOpen && <>
      {error}
      <Button type="button" variant="outline" disabled={disabled || uploading} onClick={() => setBrowseOpen(true)}>Resume upload</Button>
    </>}
    <Dialog open={pending?.mode === "browse" && browseOpen} onOpenChange={(open) => { if (!open) dismiss() }}>
      <DialogContent showCloseButton={!uploading}>
        <DialogHeader>
          <DialogTitle>Upload dossier documents</DialogTitle>
          <DialogDescription>Each Markdown file is saved and attached as a source when its upload completes.</DialogDescription>
        </DialogHeader>
        {pending?.mode === "browse" && form}
      </DialogContent>
    </Dialog>
  </section>
}
