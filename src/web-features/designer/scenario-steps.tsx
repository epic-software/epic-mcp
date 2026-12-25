import { useEffect, useLayoutEffect } from "react"
import { Pencil, Plus } from "lucide-react"
import { useDraftSignal } from "@epic/web-ui/chrome/leave-guard"
import { Button } from "@epic/web-ui/components/button"
import { Dialog, DialogContent, DialogDescription, DialogFooter, DialogHeader, DialogTitle } from "@epic/web-ui/components/dialog"
import { Input } from "@epic/web-ui/components/input"
import { Textarea } from "@epic/web-ui/components/textarea"
import { useWrites } from "../host.tsx"
import { designerReadUnavailable, useDesignerData } from "./designer-read.ts"
import type { DesignerGateway } from "./gateway.ts"
import type { ProcessStep as Step } from "./payloads.ts"
import type { ScenarioScope } from "./scenario-model.ts"
import { saveStepDraft, useStepDraft, type StepDraft } from "./step-draft.ts"
import { SaveNotes } from "./save-notes.tsx"

export function ScenarioSteps({ gateway, scope, flowId, onEditing }: {
  gateway: DesignerGateway; scope: ScenarioScope; flowId: string; onEditing: (editing: boolean) => void
}) {
  const allowed = useWrites("designer")("saveFlow")
  // The open editor is a draft in the workspace scope, so its text and its save outlive a remount of this page.
  // The held draft restores the page guard even when the editor opens on a different mount.
  const [draft, setDraft, held] = useStepDraft(scope, flowId)
  const open = held.dirty()
  const [result, setResult, refreshError, readError] = useDesignerData(["flow", { ...scope, flowId }],
    signal => gateway.flow({ ...scope, flowId }, { signal }), { retainOnUnavailable: open })
  const denied = readError !== undefined && !designerReadUnavailable(readError)
  const flow = result?.data
  const steps = flow?.steps.filter(step => !step.retiredAtUtc).sort((a, b) => a.position - b.position) ?? []
  function close() {
    held.clear()
  }
  useLayoutEffect(() => {
    if (denied) held.clear()
    onEditing(open && !denied)
  }, [denied, held, onEditing, open])
  // The shell asked about this open editor, and the person gave it up. The workspace scope would show it again on the next page.
  const page = useDraftSignal()
  useEffect(() => {
    if (!open || !page) return
    page.addEventListener("abort", held.clear)
    return () => page.removeEventListener("abort", held.clear)
  }, [held, open, page])
  // A save answers to the draft, and another page than this one may have sent it.
  // The page that is mounted when the answer is there shows the saved steps and ends the draft, before paint.
  const saved = draft?.saved
  useLayoutEffect(() => {
    if (!saved || denied) return
    setResult({ data: saved })
    held.clear()
  }, [denied, saved, setResult, held])

  const stepList = result?.error ? <p role="alert" className="text-sm text-destructive">{result.error}</p>
      : !result ? <p role="status" className="text-sm text-muted-foreground">Loading process steps…</p>
      : steps.length ? <ol className="space-y-2">
        {steps.map((step, index) => <li key={step.id} className="flex min-w-0 gap-3 rounded-lg border bg-card p-3 text-sm">
          <span aria-hidden className="flex size-6 shrink-0 items-center justify-center rounded-full bg-muted text-xs font-medium tabular-nums">{index + 1}</span>
          <div className="min-w-0 space-y-1">
            <h4 className="font-medium">{step.label}</h4>
            <p className="whitespace-pre-wrap text-muted-foreground">{step.description}</p>
          </div>
        </li>)}
      </ol> : <p className="text-sm text-muted-foreground">No steps in this process yet.</p>

  return <section className="space-y-4" aria-labelledby="process-steps">
    <div className="flex flex-wrap items-center justify-between gap-2">
      <h3 id="process-steps" className="text-lg font-semibold tracking-[-0.018em]">Process steps</h3>
      {flow && allowed && <Button type="button" size="sm" variant="outline" onClick={() => {
        setDraft({ flow: flow.flow, childPositions: flow.directChildPositions, steps })
      }}>
        {steps.length ? <Pencil aria-hidden /> : <Plus aria-hidden />}{steps.length ? "Edit steps" : "Add steps"}
      </Button>}
    </div>
    {stepList}
    {refreshError && <p role="alert" className="text-sm text-destructive">{refreshError}</p>}
    {open && !denied && draft && <StepEditor draft={draft} allowed={allowed} onClose={close} onSave={() => void saveStepDraft(gateway, scope, held)}
      uncertain={Boolean(gateway.idempotentWrites && !draft.saving && draft.attempt?.uncertain)}
      onSteps={change => setDraft(current => current && { ...current, steps: change(current.steps) })} />}
  </section>
}

/** Shows one open draft. The editor holds nothing of its own, so another instance shows the same text, save and error. */
function StepEditor({ draft, allowed, uncertain, onSteps, onSave, onClose }: {
  draft: StepDraft
  allowed: boolean
  /** The steps may have been saved, and only the same request can tell. */
  uncertain: boolean
  onSteps: (change: (current: Step[]) => Step[]) => void
  onSave: () => void
  onClose: () => void
}) {
  const { steps, flow: flowAtOpen, childPositions: childPositionsAtOpen, saving = false, error } = draft

  function addStep() {
    const position = Math.max(-1, ...childPositionsAtOpen, ...steps.map(step => step.position)) + 1
    onSteps(current => [...current, { id: crypto.randomUUID(), label: "", description: "", position }])
  }

  function editStep(id: string, edit: Partial<Pick<Step, "label" | "description">>) {
    onSteps(current => current.map(step => step.id === id ? { ...step, ...edit } : step))
  }

  return <Dialog open onOpenChange={open => { if (!open && !saving) onClose() }}>
    <DialogContent className="flex max-h-[calc(100dvh_-_2rem)] flex-col overflow-hidden sm:max-w-2xl"
      showCloseButton={!saving} onEscapeKeyDown={event => { if (saving) event.preventDefault() }}
      onInteractOutside={event => { if (saving) event.preventDefault() }}>
      <DialogHeader className="shrink-0">
        <DialogTitle>Edit process steps</DialogTitle>
        <DialogDescription>{flowAtOpen.name}</DialogDescription>
      </DialogHeader>
      <form onSubmit={event => { event.preventDefault(); onSave() }} className="flex min-h-0 flex-col gap-4">
        <div className="min-h-0 flex-1 space-y-3 overflow-y-auto px-1 pb-1">
          {steps.map((step, index) => <fieldset key={step.id} disabled={saving || uncertain} className="space-y-3 rounded-lg border p-3">
            <label className="grid gap-2 text-sm font-medium">Step {index + 1}
              <Input required value={step.label} onChange={event => editStep(step.id, { label: event.target.value })} />
            </label>
            <label className="grid gap-2 text-sm font-medium">Step {index + 1} description
              <Textarea required value={step.description} onChange={event => editStep(step.id, { description: event.target.value })} />
            </label>
          </fieldset>)}
        </div>
        <Button type="button" size="sm" variant="outline" className="self-start" disabled={saving || uncertain} onClick={addStep}><Plus aria-hidden /> Add step</Button>
        {error && <p role="alert" className="text-sm text-destructive">{error}</p>}
        <SaveNotes allowed={allowed} uncertain={uncertain} />
        <DialogFooter className="shrink-0">
          <Button type="button" variant="ghost" disabled={saving} onClick={onClose}>Cancel</Button>
          <Button variant="contrast" type="submit" disabled={saving || !allowed || !steps.length}>
            {saving ? "Saving…" : uncertain ? "Retry same request" : "Save steps"}</Button>
        </DialogFooter>
      </form>
    </DialogContent>
  </Dialog>
}
