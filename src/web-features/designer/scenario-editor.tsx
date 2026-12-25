import { useState, type FormEvent } from "react"
import { Plus, Trash2 } from "lucide-react"
import { Button } from "@epic/web-ui/components/button"
import { Dialog, DialogContent, DialogDescription, DialogFooter, DialogHeader, DialogTitle } from "@epic/web-ui/components/dialog"
import { Input } from "@epic/web-ui/components/input"
import { Textarea } from "@epic/web-ui/components/textarea"
import { errorMessage } from "../errors.ts"
import { useWrites } from "../host.tsx"
import { createWriteAttempt } from "../write.ts"
import type { DesignerGateway, SaveScenarioRequest } from "./gateway.ts"
import { entriesProblem, first, scenarioProblem } from "./limits.ts"
import { SaveNotes } from "./save-notes.tsx"
import type { Scenario, ScenarioPlacement, ScenarioScope } from "./scenario-model.ts"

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

type NarrativeEntry = { id: string; text: string; original?: string }

function editableEntries(entries: string[] = []): NarrativeEntry[] {
  return entries.map((text, index) => ({ id: String(index), text, original: text }))
}

function entryValues(entries: NarrativeEntry[]) {
  return entries.map(({ text, original }) =>
    original !== undefined && normalizeLineEndings(text) === normalizeLineEndings(original) ? original : text,
  ).filter(text => text.trim())
}

function NarrativeListEditor({ label, item, entries, onChange }: {
  label: string
  item: string
  entries: NarrativeEntry[]
  onChange: (entries: NarrativeEntry[]) => void
}) {
  const [addedId, setAddedId] = useState<string>()

  function addEntry() {
    const id = crypto.randomUUID()
    setAddedId(id)
    onChange([...entries, { id, text: "" }])
  }

  return <fieldset className="min-w-0 space-y-2">
    <legend className="text-sm font-medium">{label}</legend>
    {entries.map((entry, index) => <div key={entry.id} className="flex items-start gap-2">
      <Textarea aria-label={`${item} ${index + 1}`} rows={2} className="min-h-12" value={entry.text}
        autoFocus={entry.id === addedId} onChange={event => {
          const text = event.target.value
          onChange(entries.map(current => current.id === entry.id ? { ...current, text } : current))
        }} />
      <Button type="button" variant="ghost" size="icon-sm" aria-label={`Remove ${item.toLowerCase()} ${index + 1}`}
        onClick={() => onChange(entries.filter(current => current.id !== entry.id))}><Trash2 aria-hidden /></Button>
    </div>)}
    <Button type="button" variant="outline" size="sm" onClick={addEntry}><Plus aria-hidden />Add {item.toLowerCase()}</Button>
  </fieldset>
}

type ScenarioEdit = Omit<SaveScenarioRequest, "operationId">

export function ScenarioEditor({ gateway, scope, draft, onClose, onSaved }: {
  gateway: DesignerGateway
  scope: ScenarioScope
  draft: { id: string; scenario?: Scenario; placement?: ScenarioPlacement }
  onClose: () => void
  onSaved: (scenario: Scenario) => void
}) {
  const original = draft.scenario?.narrative
  const [preconditions, setPreconditions] = useState(() => editableEntries(original?.startingFacts.preconditions))
  const [assumptions, setAssumptions] = useState(() => editableEntries(original?.startingFacts.assumptions))
  const [information, setInformation] = useState(() => editableEntries(original?.interaction.informationUsed))
  const [outcomes, setOutcomes] = useState(() => editableEntries(original?.successfulOutcome))
  const [newProcessFlowId] = useState(() => draft.scenario ? undefined : crypto.randomUUID())
  const allowed = useWrites("designer")(draft.scenario ? "saveScenario" : "createScenario")
  const [attempt] = useState(createWriteAttempt)
  // An edit that may have been saved, for a server that can tell when it gets the same request again.
  const [uncertain, setUncertain] = useState<ScenarioEdit>()
  const [saving, setSaving] = useState(false)
  const [error, setError] = useState("")

  function edited(form: HTMLFormElement): ScenarioEdit {
    const fields = new FormData(form)
    return {
      ...scope, id: draft.id, title: String(fields.get("title")), newProcessFlowId, expectedVersion: draft.scenario?.version ?? null,
      narrative: {
        businessPurpose: narrativeText(fields.get("purpose"), original?.businessPurpose),
        startingFacts: {
          preconditions: entryValues(preconditions),
          assumptions: entryValues(assumptions),
        },
        interaction: {
          participant: narrativeText(fields.get("participant"), original?.interaction.participant, singleLine),
          trigger: narrativeText(fields.get("trigger"), original?.interaction.trigger, singleLine),
          informationUsed: entryValues(information), actions: original?.interaction.actions ?? [],
        },
        successfulOutcome: entryValues(outcomes),
        alternativeOutcomes: original?.alternativeOutcomes ?? [],
        openQuestions: original?.openQuestions ?? [],
        sourceSections: original?.sourceSections ?? "",
        placement: original?.placement ?? draft.placement,
        processDiagram: narrativeText(fields.get("processDiagram"), original?.processDiagram),
      },
    }
  }

  async function save(event: FormEvent<HTMLFormElement>) {
    event.preventDefault()
    if (saving || !allowed) return
    const edit = uncertain ?? edited(event.currentTarget)
    const texts = (entries: NarrativeEntry[]) => entries.map(entry => entry.text)
    const problem = first([scenarioProblem(edit.title, edit.narrative),
      entriesProblem("Preconditions", "Precondition", texts(preconditions)), entriesProblem("Assumptions", "Assumption", texts(assumptions)),
      entriesProblem("Information used", "Information item", texts(information)), entriesProblem("Successful outcome", "Outcome", texts(outcomes))])
    if (problem) return setError(problem)
    setSaving(true)
    setError("")
    try {
      onSaved(await attempt.send(edit, request => gateway.saveScenario(request)))
    } catch (failure) {
      if (gateway.idempotentWrites && attempt.uncertain) setUncertain(edit)
      setError(errorMessage(failure, "The scenario could not be saved."))
      setSaving(false)
    }
  }

  return <Dialog open modal={false} onOpenChange={open => { if (!open && !saving) onClose() }}>
    <DialogContent className="flex max-h-[calc(100dvh_-_2rem)] flex-col overflow-hidden sm:max-w-2xl"
      showCloseButton={!saving} onEscapeKeyDown={event => { if (saving) event.preventDefault() }}
      onInteractOutside={event => event.preventDefault()}>
      <DialogHeader className="shrink-0">
        <DialogTitle>{original ? "Edit scenario" : "New process"}</DialogTitle>
        <DialogDescription>{original ? draft.scenario?.title : draft.placement?.section ?? "Create a scenario in this context."}</DialogDescription>
      </DialogHeader>
      <form onSubmit={save} className="flex min-h-0 flex-col gap-4">
        <fieldset disabled={saving || uncertain !== undefined} className="grid min-h-0 min-w-0 flex-1 gap-4 overflow-y-auto px-1 pb-1 sm:grid-cols-2">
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
          <NarrativeListEditor label="Preconditions" item="Precondition" entries={preconditions} onChange={setPreconditions} />
          <NarrativeListEditor label="Assumptions" item="Assumption" entries={assumptions} onChange={setAssumptions} />
          <NarrativeListEditor label="Information used" item="Information item" entries={information} onChange={setInformation} />
          <NarrativeListEditor label="Successful outcome" item="Outcome" entries={outcomes} onChange={setOutcomes} />
          <label className="grid gap-2 text-sm font-medium sm:col-span-2">Process diagram (Mermaid)
            <Textarea name="processDiagram" className="font-mono" spellCheck={false} defaultValue={original?.processDiagram ?? ""} />
          </label>
        </fieldset>
        {error && <p role="alert" className="text-sm text-destructive">{error}</p>}
        <SaveNotes allowed={allowed} uncertain={uncertain !== undefined} />
        <DialogFooter className="shrink-0">
          <Button type="button" variant="ghost" disabled={saving} onClick={onClose}>Cancel</Button>
          <Button variant="contrast" type="submit" disabled={saving || !allowed}>
            {saving ? "Saving…" : uncertain ? "Retry same request" : original ? "Save scenario" : "Create process"}</Button>
        </DialogFooter>
      </form>
    </DialogContent>
  </Dialog>
}
