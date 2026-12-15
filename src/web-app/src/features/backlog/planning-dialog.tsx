import { useState, type FormEvent } from "react"
import { useReportedDraft } from "@epic/web-ui/chrome/leave-guard"
import { Button } from "@epic/web-ui/components/button"
import { Dialog, DialogContent, DialogDescription, DialogHeader, DialogTitle } from "@epic/web-ui/components/dialog"
import { useModelContext } from "@epic/web-ui/components/model-context"
import { errorMessage, ToolError } from "@epic/web-ui/tools"
import { afterSave, Editor, prepare } from "./editor"
import type { Mutation, View } from "./gateway"
import { Details } from "./details"
import type { Panel, Tab } from "./rows"

const titles = { gate: "gate", requirement: "requirement", item: "work item", evidence: "evidence", test: "acceptance test", milestone: "milestone",
  mapping: "gate mapping", scenario: "business scenario", baseline: "baseline", decision: "decision" }

type Props = {
  panel: Panel; data: View; destination: string; pending: boolean; open: (panel: Panel) => void; close: () => void
  save: (edit: Mutation) => Promise<void>; saved: (kind: Tab) => void
}

export function PlanningDialog({ panel, destination, open, close, ...props }: Props) {
  const [busy, setBusy] = useState(false)
  const [dirty, setDirty] = useState(false)
  const [discard, setDiscard] = useState(false)
  const [error, setError] = useState("")
  const [uncertain, setUncertain] = useState<Mutation>()
  useReportedDraft("Backlog", dirty || busy)
  useModelContext("detail", panel.id ? { items: [{ kind: panel.kind, ids: { id: panel.id } }] } : undefined)
  const title = titles[panel.kind]
  const prefix = panel.edit ? panel.id ? "Edit " : panel.kind === "decision" || panel.kind === "evidence" ? "Record " : "New " : ""
  const requestClose = () => {
    if (busy) return
    if (dirty || uncertain) setDiscard(true)
    else close()
  }
  async function submit(event: FormEvent<HTMLFormElement>) {
    event.preventDefault()
    if (busy || props.pending) return
    setError("")
    let request: Mutation | undefined
    try {
      request = uncertain ?? prepare(new FormData(event.currentTarget), panel, props.data)
      setBusy(true)
      await props.save(request)
      props.saved(afterSave(panel))
    } catch (failure) {
      const confirmedRefusal = failure instanceof ToolError && (failure.writeOutcome === "NotCommitted" || failure.writeOutcome === "Rejected")
      if (request && !confirmedRefusal) setUncertain(request)
      if (failure instanceof ToolError && failure.writeOutcome === "NotCommitted") setUncertain(undefined)
      setError(errorMessage(failure, "The save could not be confirmed."))
    } finally { setBusy(false) }
  }
  return <Dialog open onOpenChange={value => { if (!value) requestClose() }}>
    <DialogContent className="max-h-[90dvh] overflow-y-auto wrap-anywhere sm:max-w-2xl" showCloseButton={!busy}
      onInteractOutside={e => { if (panel.edit) e.preventDefault() }}>
      <DialogHeader>
        <DialogTitle className="pr-6 leading-snug first-letter:uppercase">{prefix}{title}{panel.id && " · " + panel.id}</DialogTitle>
        <DialogDescription>{destination}{panel.edit && " · Required fields are marked *"}</DialogDescription>
      </DialogHeader>
      {panel.edit ? <form key={panel.kind} onSubmit={submit} onChange={() => { setDirty(true); setDiscard(false) }} className="min-w-0 space-y-4">
        <fieldset disabled={busy || !!uncertain} className="min-w-0 space-y-4">
          <Editor panel={panel} data={props.data} />
        </fieldset>
        <div className="sticky -bottom-6 space-y-3 border-t bg-background py-4">
          {error && <p role="alert" className="text-sm text-destructive">{error}</p>}
          {uncertain && <p className="text-sm">The save may have succeeded. Retry the same request or close and refresh before creating another edit.</p>}
          {discard ? <div className="flex flex-wrap items-center justify-end gap-2">
            <span className="mr-auto text-sm">Discard this draft?</span>
            <Button type="button" variant="outline" onClick={() => setDiscard(false)}>Keep editing</Button>
            <Button type="button" variant="destructive" onClick={close}>Discard draft</Button>
          </div> : <div className="flex justify-end gap-2">
            <Button type="button" variant="outline" onClick={requestClose} disabled={busy}>Cancel</Button>
            <Button type="submit" disabled={busy || props.pending}>{busy ? "Saving…" : uncertain ? "Retry same request" : "Save " + title}</Button>
          </div>}
        </div>
      </form> : <Details key={panel.kind + panel.id} panel={panel} data={props.data} open={open} />}
    </DialogContent>
  </Dialog>
}
