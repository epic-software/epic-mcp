import { useState, type FormEvent } from "react"
import type { App } from "@modelcontextprotocol/ext-apps"
import { Button } from "@epic/web-ui/components/button"
import { Dialog, DialogContent, DialogDescription, DialogFooter, DialogHeader, DialogTitle } from "@epic/web-ui/components/dialog"
import { Input } from "@epic/web-ui/components/input"
import { Textarea } from "@epic/web-ui/components/textarea"
import { callDesigner } from "./designer-gateway"
import type { Scenario, ScenarioPlacement, ScenarioScope } from "./scenario-model"

function normalizeLineEndings(text: string) {
  return text.replace(/\r\n?/g, "\n")
}

function singleLine(text: string) {
  return text.replace(/[\r\n]/g, "")
}

function narrativeText(value: FormDataEntryValue | null, original: string | null | undefined, display = normalizeLineEndings) {
  const text = String(value ?? "")
  return typeof original === "string" && display(text) === display(original) ? original : text
}

function narrativeEntries(value: FormDataEntryValue | null, original: string[] = []) {
  const text = normalizeLineEndings(String(value ?? ""))
  if (text === normalizeLineEndings(original.join("\n"))) return original
  return text.split("\n").map(line => line.trim()).filter(Boolean)
}

export function ScenarioEditor({ app, scope, draft, onClose, onSaved }: {
  app: App
  scope: ScenarioScope
  draft: { id: string; scenario?: Scenario; placement?: ScenarioPlacement }
  onClose: () => void
  onSaved: (scenario: Scenario) => void
}) {
  const original = draft.scenario?.narrative
  const [newProcessFlowId] = useState(() => draft.scenario ? undefined : crypto.randomUUID())
  const [saving, setSaving] = useState(false)
  const [error, setError] = useState("")

  async function save(event: FormEvent<HTMLFormElement>) {
    event.preventDefault()
    if (saving) return
    const fields = new FormData(event.currentTarget)
    setSaving(true)
    setError("")
    try {
      const scenario = await callDesigner<Scenario>(app, "designer_scenario_save", { request: {
        ...scope, id: draft.id, title: String(fields.get("title")), newProcessFlowId, expectedVersion: draft.scenario?.version,
        narrative: {
          businessPurpose: narrativeText(fields.get("purpose"), original?.businessPurpose),
          startingFacts: {
            preconditions: narrativeEntries(fields.get("preconditions"), original?.startingFacts.preconditions),
            assumptions: narrativeEntries(fields.get("assumptions"), original?.startingFacts.assumptions),
          },
          interaction: {
            participant: narrativeText(fields.get("participant"), original?.interaction.participant, singleLine),
            trigger: narrativeText(fields.get("trigger"), original?.interaction.trigger, singleLine),
            informationUsed: narrativeEntries(fields.get("information"), original?.interaction.informationUsed), actions: original?.interaction.actions ?? [],
          },
          successfulOutcome: narrativeEntries(fields.get("outcome"), original?.successfulOutcome),
          alternativeOutcomes: original?.alternativeOutcomes ?? [],
          openQuestions: original?.openQuestions ?? [],
          sourceSections: original?.sourceSections ?? "",
          placement: original?.placement ?? draft.placement,
          processDiagram: narrativeText(fields.get("processDiagram"), original?.processDiagram),
        },
      } })
      onSaved(scenario)
    } catch (failure) {
      setError(failure instanceof Error ? failure.message : "The scenario could not be saved.")
      setSaving(false)
    }
  }

  return <Dialog open onOpenChange={open => { if (!open && !saving) onClose() }}>
    <DialogContent className="flex max-h-[calc(100dvh_-_2rem)] flex-col overflow-hidden sm:max-w-2xl"
      showCloseButton={!saving} onEscapeKeyDown={event => { if (saving) event.preventDefault() }}
      onInteractOutside={event => { if (saving) event.preventDefault() }}>
      <DialogHeader className="shrink-0">
        <DialogTitle>{original ? "Edit scenario" : "New process"}</DialogTitle>
        <DialogDescription>{original ? draft.scenario?.title : draft.placement?.section ?? "Create a scenario in this context."}</DialogDescription>
      </DialogHeader>
      <form onSubmit={save} className="flex min-h-0 flex-col gap-4">
        <fieldset disabled={saving} className="grid min-h-0 min-w-0 flex-1 gap-4 overflow-y-auto px-1 pb-1 sm:grid-cols-2">
          <label className="grid gap-2 text-sm font-medium sm:col-span-2">Title
            <Input name="title" required defaultValue={draft.scenario?.title} />
          </label>
          <label className="grid gap-2 text-sm font-medium sm:col-span-2">Business purpose
            <Textarea name="purpose" required defaultValue={original?.businessPurpose} />
          </label>
          <label className="grid gap-2 text-sm font-medium">Participant
            <Input name="participant" required defaultValue={original?.interaction.participant} />
          </label>
          <label className="grid gap-2 text-sm font-medium">Trigger
            <Input name="trigger" required defaultValue={original?.interaction.trigger} />
          </label>
          <label className="grid gap-2 text-sm font-medium">Preconditions
            <Textarea name="preconditions" placeholder="One per line" defaultValue={original?.startingFacts.preconditions.join("\n")} />
          </label>
          <label className="grid gap-2 text-sm font-medium">Assumptions
            <Textarea name="assumptions" placeholder="One per line" defaultValue={original?.startingFacts.assumptions.join("\n")} />
          </label>
          <label className="grid gap-2 text-sm font-medium">Information used
            <Textarea name="information" placeholder="One per line" defaultValue={original?.interaction.informationUsed.join("\n")} />
          </label>
          <label className="grid gap-2 text-sm font-medium">Successful outcome
            <Textarea name="outcome" placeholder="One per line" defaultValue={original?.successfulOutcome.join("\n")} />
          </label>
          <label className="grid gap-2 text-sm font-medium sm:col-span-2">Process diagram (Mermaid)
            <Textarea name="processDiagram" className="font-mono" spellCheck={false} defaultValue={original?.processDiagram ?? ""} />
          </label>
        </fieldset>
        {error && <p role="alert" className="text-sm text-destructive">{error}</p>}
        <DialogFooter className="shrink-0">
          <Button type="button" variant="ghost" disabled={saving} onClick={onClose}>Cancel</Button>
          <Button type="submit" disabled={saving}>{saving ? "Saving…" : original ? "Save scenario" : "Create process"}</Button>
        </DialogFooter>
      </form>
    </DialogContent>
  </Dialog>
}
