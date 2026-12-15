import { useState, type FormEvent } from "react"
import { Pencil, Plus } from "lucide-react"
import { useReportedDraft } from "@epic/web-ui/chrome/leave-guard"
import { Button } from "@epic/web-ui/components/button"
import { Dialog, DialogContent, DialogDescription, DialogFooter, DialogHeader, DialogTitle } from "@epic/web-ui/components/dialog"
import { Input } from "@epic/web-ui/components/input"
import { errorMessage, ToolError } from "@epic/web-ui/tools"
import { refused, type Mutation, type View } from "./gateway"

type Props = {
  data: View
  pending: boolean
  destination: string
  select: (id: string) => void
  save: (edit: Mutation, retry: boolean) => Promise<void>
  reload: () => void
}

export function BacklogPicker(props: Props) {
  const { data, select, pending, destination } = props
  const [mode, setMode] = useState<"create" | "rename">()
  const current = data.backlogs.find(b => b.id === data.backlogId)!
  return <div className="min-w-0 max-w-full">
    <div className="flex flex-wrap items-center gap-2">
      <h1 className="text-2xl font-semibold tracking-tight">Backlog</h1>
      <div className="flex min-w-0 max-w-full items-center gap-1">
        <select aria-label="Active backlog" value={current.id} title={current.name} disabled={pending}
          className="h-9 min-w-0 max-w-56 truncate rounded-md border border-input bg-background px-2 text-sm font-medium shadow-xs focus-visible:ring-2 focus-visible:ring-ring"
          onChange={event => select(event.target.value)}>
          {data.backlogs.map(b => <option key={b.id} value={b.id}>{b.name}</option>)}
        </select>
        <Button size="icon-sm" variant="ghost" aria-label="Rename backlog" title="Rename backlog" disabled={pending}
          onClick={() => setMode("rename")}><Pencil aria-hidden /></Button>
      </div>
      <Button size="sm" variant="ghost" disabled={pending} onClick={() => setMode("create")}><Plus aria-hidden />New backlog</Button>
    </div>
    <p className="mt-1 text-xs wrap-anywhere text-muted-foreground">{destination} · Revision {data.plan.revision}</p>
    {mode && <NameDialog {...props} create={mode === "create"} close={() => setMode(undefined)} />}
  </div>
}

function NameDialog(props: Props & { create: boolean; close: () => void }) {
  const { create, close, pending } = props
  const [snapshot] = useState(props.data)
  const current = snapshot.backlogs.find(b => b.id === snapshot.backlogId)!
  const initial = create ? "" : current.name
  const [name, setName] = useState(initial)
  const [busy, setBusy] = useState(false)
  const [uncertain, setUncertain] = useState<Mutation>()
  const [error, setError] = useState("")
  const trimmed = name.trim().normalize()
  const duplicate = snapshot.backlogs.some(b => (create || b.id !== current.id) && b.name.toUpperCase() === trimmed.toUpperCase())
  useReportedDraft("Backlog", busy || !!uncertain || name !== initial)

  async function submit(event: FormEvent<HTMLFormElement>) {
    event.preventDefault()
    if (busy || pending || !trimmed || duplicate || trimmed === initial) return
    const edit = uncertain ?? { backlogId: current.id, expectedVersion: snapshot.version, operationId: crypto.randomUUID(),
      ...(create ? { createBacklog: trimmed } : { renameBacklog: trimmed }) }
    setBusy(true)
    setError("")
    try {
      await props.save(edit, !!uncertain)
      close()
      if (create) props.select(edit.operationId)
      else props.reload()
    } catch (failure) {
      if (!refused(failure)) setUncertain(edit)
      if (failure instanceof ToolError && failure.writeOutcome === "NotCommitted") setUncertain(undefined)
      setError(errorMessage(failure, "The backlog change could not be confirmed."))
    } finally { setBusy(false) }
  }

  return <Dialog open onOpenChange={open => { if (!open && !busy && !uncertain) close() }}>
    <DialogContent showCloseButton={!busy && !uncertain} className="backlog-type sm:max-w-md" onInteractOutside={event => event.preventDefault()}>
      <DialogHeader>
        <DialogTitle>{create ? "New backlog" : "Rename backlog"}</DialogTitle>
        <DialogDescription className="wrap-anywhere">{props.destination}</DialogDescription>
      </DialogHeader>
      <form className="space-y-4" onSubmit={submit}>
        <label className="block space-y-2 text-sm font-medium">
          <span>Backlog name</span>
          <Input value={name} onChange={event => setName(event.target.value)} maxLength={100} required readOnly={busy || !!uncertain}
            aria-invalid={duplicate} placeholder="e.g. Mobile launch" />
        </label>
        <p className="text-sm leading-5 text-muted-foreground">{create
          ? "Start with an empty plan. All backlogs in this workspace share requirement wording and available scenarios."
          : "The plan keeps its links, history and decisions."}</p>
        {(duplicate || error) && <p role="alert" className="text-sm wrap-anywhere text-destructive">
          {duplicate ? "This workspace already has a backlog with that name." : error}</p>}
        {uncertain && <p className="text-sm">The change may have been saved. Retry with the same details or close and refresh to check.</p>}
        <DialogFooter>
          <Button type="button" variant="outline" disabled={busy} onClick={close}>{uncertain ? "Close" : "Cancel"}</Button>
          <Button type="submit" disabled={busy || pending || !trimmed || duplicate || trimmed === initial}>
            {busy ? "Saving…" : uncertain ? "Retry save" : create ? "Create backlog" : "Save name"}
          </Button>
        </DialogFooter>
      </form>
    </DialogContent>
  </Dialog>
}
