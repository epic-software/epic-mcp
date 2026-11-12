import { useRef, useState, type FormEvent } from "react"
import { Alert, AlertDescription } from "@epic/web-ui/components/alert"
import { Button } from "@epic/web-ui/components/button"
import { Dialog, DialogContent, DialogDescription, DialogFooter, DialogHeader, DialogTitle } from "@epic/web-ui/components/dialog"
import { Input } from "@epic/web-ui/components/input"
import { Label } from "@epic/web-ui/components/label"
import { Select, SelectContent, SelectItem, SelectTrigger, SelectValue } from "@epic/web-ui/components/select"
import { Textarea } from "@epic/web-ui/components/textarea"

import type { DossierScope } from "./dossier-model"
import type { IndexGateway } from "./gateway"
import type { IndexFolder } from "./index-navigation"
import { MarkdownDropzone, prepareMarkdownUpload } from "./markdown-upload"

type QueuedFile = { file: File; revision: string }
type UploadBatch = { mode: "drop" | "browse"; remaining: QueuedFile[] }

function queue(files: File[]) {
  return files.map((file): QueuedFile => ({ file, revision: crypto.randomUUID() }))
}

export function DossierUpload({ scope, folders, gateway, needsSummary, disabled, uploading, onUploadingChange, onUploaded }: {
  scope: DossierScope
  folders: IndexFolder[]
  gateway: IndexGateway
  needsSummary: boolean
  disabled: boolean
  uploading: boolean
  onUploadingChange: (uploading: boolean) => void
  onUploaded: () => Promise<void>
}) {
  const [pending, setPending] = useState<UploadBatch>()
  const [folder, setFolder] = useState("default")
  const [summary, setSummary] = useState("")
  const [started, setStarted] = useState(false)
  const [error, setError] = useState("")
  const [status, setStatus] = useState("")
  const inFlight = useRef(false)

  async function uploadBatch(batch: UploadBatch, folderId: string | null, executiveSummary: string | null) {
    if (disabled || inFlight.current || !batch.remaining.length || (needsSummary && !executiveSummary)) return
    inFlight.current = true
    onUploadingChange(true)
    setStarted(true)
    setError("")
    let activeFile = batch.remaining[0].file.name
    let completed = false
    try {
      for (const [position, { file, revision }] of batch.remaining.entries()) {
        activeFile = file.name
        setStatus("Uploading " + activeFile + "…")
        const upload = await prepareMarkdownUpload(file)
        await gateway.call("dossierUpload", { ...scope, ...upload, uploadRevisionId: revision, folderId, executiveSummary })
        setPending({ ...batch, remaining: batch.remaining.slice(position + 1) })
      }
      completed = true
    } catch (failure) {
      setStatus("")
      setError(activeFile + ". " + (failure instanceof Error ? failure.message : "Could not upload this file."))
    } finally {
      try {
        await onUploaded()
        if (completed) {
          setPending(undefined)
          setStatus("Upload complete.")
        }
      } finally {
        inFlight.current = false
        onUploadingChange(false)
      }
    }
  }

  function choose(files: File[]) {
    if (disabled || inFlight.current || pending?.mode === "drop") return
    const batch: UploadBatch = { mode: files.length ? "drop" : "browse", remaining: queue(files) }
    setStarted(false)
    setError("")
    setStatus("")
    setFolder("default")
    setSummary("")
    setPending(batch)
    if (batch.mode === "drop" && !needsSummary) void uploadBatch(batch, null, null)
  }

  function submit(event: FormEvent<HTMLFormElement>) {
    event.preventDefault()
    if (!pending) return
    const folderId = pending.mode === "browse" && folder !== "default" ? folder : null
    void uploadBatch(pending, folderId, summary.trim() || null)
  }

  const form = pending && <form className="space-y-4" onSubmit={submit}>
    {needsSummary && <div className="space-y-2">
      <Label htmlFor="dossier-upload-summary">Executive summary</Label>
      <p id="dossier-upload-summary-help" className="text-sm text-muted-foreground">Epic saves this required summary with the first file.</p>
      <Textarea id="dossier-upload-summary" required disabled={started} value={summary}
        aria-describedby="dossier-upload-summary-help" onChange={(event) => setSummary(event.target.value)} />
    </div>}
    {pending.mode === "browse" && <>
      <div className="space-y-2">
        <Label htmlFor="dossier-upload-folder">Source folder</Label>
        <Select value={folder} onValueChange={setFolder} disabled={started}>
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
        <Input id="dossier-upload-files" type="file" accept=".md" multiple disabled={started}
          onChange={(event) => setPending({ ...pending, remaining: queue(Array.from(event.target.files ?? [])) })} />
      </div>
    </>}
    {pending.remaining.length > 0 && <ul aria-label="Files to upload" className="max-h-32 space-y-1 overflow-auto text-sm">
      {pending.remaining.map(({ file, revision }) => <li key={revision} className="wrap-anywhere">{file.name}</li>)}
    </ul>}
    {error && <Alert variant="destructive" role="alert"><AlertDescription>{error}</AlertDescription></Alert>}
    <DialogFooter>
      <Button type="button" variant="outline" disabled={uploading} onClick={() => setPending(undefined)}>Cancel</Button>
      <Button type="submit" disabled={uploading || !pending.remaining.length || (needsSummary && !summary.trim())}>
        {uploading ? "Uploading…" : error ? "Retry upload" : "Upload"}
      </Button>
    </DialogFooter>
  </form>

  return <section aria-label="Upload dossier sources" className="self-start space-y-3 rounded-xl border bg-card p-4 text-card-foreground">
    <h2 className="font-semibold">Upload documents</h2>
    <p className="text-sm text-muted-foreground">Drop Markdown files to upload to Dossier sources.</p>
    <MarkdownDropzone multiple disabled={disabled || uploading || pending?.mode === "drop"} onChoose={choose} />
    {status && <p role="status" className="wrap-anywhere text-sm text-muted-foreground">{status}</p>}
    {pending?.mode === "drop" && !uploading && form}
    <Dialog open={pending?.mode === "browse"} onOpenChange={(open) => { if (!open && !uploading) setPending(undefined) }}>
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
