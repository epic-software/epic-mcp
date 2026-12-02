import { useState, type FormEvent } from "react"
import type { App } from "@modelcontextprotocol/ext-apps"
import { Pencil, Plus } from "lucide-react"
import { Button } from "@epic/web-ui/components/button"
import { Dialog, DialogContent, DialogDescription, DialogFooter, DialogHeader, DialogTitle } from "@epic/web-ui/components/dialog"
import { Input } from "@epic/web-ui/components/input"
import { Textarea } from "@epic/web-ui/components/textarea"
import { callDesigner, useDesignerData } from "./designer-gateway"
import type { ScenarioScope } from "./scenario-model"

type Step = { id: string; label: string; description: string; position: number }
type FlowResult = {
  flow: { id: string; name: string; parentFlowId?: string; position?: number; structureVersion: number }
  steps: (Step & { retiredAtUtc?: string })[]
  directChildPositions: number[]
}

export function ScenarioSteps({ app, scope, flowId }: {
  app: App; scope: ScenarioScope; flowId: string
}) {
  const [result, setResult] = useDesignerData<FlowResult>(app, "designer_flow_read", { ...scope, flowId })
  const [editing, setEditing] = useState(false)
  const flow = result?.data
  const steps = flow?.steps.filter(step => !step.retiredAtUtc).sort((a, b) => a.position - b.position) ?? []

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
      <h3 id="process-steps" className="text-lg font-semibold">Process steps</h3>
      {flow && <Button type="button" size="sm" variant="outline" onClick={() => setEditing(true)}>
        {steps.length ? <Pencil aria-hidden /> : <Plus aria-hidden />}{steps.length ? "Edit steps" : "Add steps"}
      </Button>}
    </div>
    {stepList}
    {editing && flow && <StepEditor app={app} scope={scope} flow={flow.flow} initial={steps} childPositions={flow.directChildPositions}
      onClose={() => setEditing(false)} onSaved={data => { setResult({ data }); setEditing(false) }} />}
  </section>
}

function StepEditor({ app, scope, flow, initial, childPositions, onClose, onSaved }: {
  app: App
  scope: ScenarioScope
  flow: FlowResult["flow"]
  initial: Step[]
  childPositions: number[]
  onClose: () => void
  onSaved: (value: FlowResult) => void
}) {
  const [steps, setSteps] = useState(initial)
  const [{ flow: flowAtOpen, childPositions: childPositionsAtOpen }] = useState(() => ({ flow, childPositions }))
  const [saving, setSaving] = useState(false)
  const [error, setError] = useState("")

  function addStep() {
    const position = Math.max(-1, ...childPositionsAtOpen, ...steps.map(step => step.position)) + 1
    setSteps([...steps, { id: crypto.randomUUID(), label: "", description: "", position }])
  }

  function editStep(id: string, edit: Partial<Pick<Step, "label" | "description">>) {
    setSteps(current => current.map(step => step.id === id ? { ...step, ...edit } : step))
  }

  async function save(event: FormEvent<HTMLFormElement>) {
    event.preventDefault()
    if (saving) return
    setSaving(true)
    setError("")

    try {
      onSaved(await callDesigner<FlowResult>(app, "designer_flow_save", { request: {
        ...scope, id: flowAtOpen.id, name: flowAtOpen.name, parentFlowId: flowAtOpen.parentFlowId, position: flowAtOpen.position,
        expectedVersion: flowAtOpen.structureVersion,
        steps: steps.map(({ id, label, description, position }) => ({ id, label, description, position })),
      } }))
    } catch (failure) {
      setError(failure instanceof Error ? failure.message : "The process steps could not be saved.")
      setSaving(false)
    }
  }

  return <Dialog open onOpenChange={open => { if (!open && !saving) onClose() }}>
    <DialogContent className="flex max-h-[calc(100dvh_-_2rem)] flex-col overflow-hidden sm:max-w-2xl"
      showCloseButton={!saving} onEscapeKeyDown={event => { if (saving) event.preventDefault() }}
      onInteractOutside={event => { if (saving) event.preventDefault() }}>
      <DialogHeader className="shrink-0">
        <DialogTitle>Edit process steps</DialogTitle>
        <DialogDescription>{flowAtOpen.name}</DialogDescription>
      </DialogHeader>
      <form onSubmit={save} className="flex min-h-0 flex-col gap-4">
        <div className="min-h-0 flex-1 space-y-3 overflow-y-auto px-1 pb-1">
          {steps.map((step, index) => <fieldset key={step.id} disabled={saving} className="space-y-3 rounded-lg border p-3">
            <label className="grid gap-2 text-sm font-medium">Step {index + 1}
              <Input required value={step.label} onChange={event => editStep(step.id, { label: event.target.value })} />
            </label>
            <label className="grid gap-2 text-sm font-medium">Step {index + 1} description
              <Textarea required value={step.description} onChange={event => editStep(step.id, { description: event.target.value })} />
            </label>
          </fieldset>)}
        </div>
        <Button type="button" size="sm" variant="outline" className="self-start" disabled={saving} onClick={addStep}><Plus aria-hidden /> Add step</Button>
        {error && <p role="alert" className="text-sm text-destructive">{error}</p>}
        <DialogFooter className="shrink-0">
          <Button type="button" variant="ghost" disabled={saving} onClick={onClose}>Cancel</Button>
          <Button type="submit" disabled={saving || !steps.length}>{saving ? "Saving…" : "Save steps"}</Button>
        </DialogFooter>
      </form>
    </DialogContent>
  </Dialog>
}
