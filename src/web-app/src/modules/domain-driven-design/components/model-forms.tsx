import { useState, type FormEvent, type ReactNode } from "react"
import { Save } from "lucide-react"

import { Button } from "@/components/ui/button"
import { Card, CardContent, CardDescription, CardHeader, CardTitle } from "@/components/ui/card"
import { Input } from "@/components/ui/input"
import { Label } from "@/components/ui/label"
import { Textarea } from "@/components/ui/textarea"
import { conceptKinds, reviewStatuses, type BoundedContext, type BoundedContextInput, type Concept, type ConceptInput } from "@/modules/domain-driven-design/domain/model"
import { conceptKindLabel } from "@/modules/domain-driven-design/lib/model-navigation"

const selectClass = "h-9 w-full min-w-0 rounded-md border border-input bg-background px-3 text-sm shadow-xs outline-none focus-visible:ring-2 focus-visible:ring-ring"

function Field({ id, label, children }: { id: string; label: string; children: ReactNode }) {
  return <div className="grid min-w-0 gap-2"><Label htmlFor={id}>{label}</Label>{children}</div>
}

function Editor({ title, children, saving, error, onSubmit, onCancel }: {
  title: string
  children: ReactNode
  saving: boolean
  error: string
  onSubmit: (event: FormEvent<HTMLFormElement>) => void
  onCancel: () => void
}) {
  return (
    <Card className="border-primary/20 shadow-none">
      <CardHeader><CardTitle>{title}</CardTitle><CardDescription>Keep definitions precise. Record uncertainty in notes.</CardDescription></CardHeader>
      <CardContent>
        <form onSubmit={onSubmit} className="grid gap-5">
          <fieldset disabled={saving} className="grid min-w-0 gap-5">{children}</fieldset>
          {error && <p role="alert" className="text-sm text-destructive">{error}</p>}
          <div className="flex flex-wrap gap-2">
            <Button type="submit" disabled={saving}><Save />{saving ? "Saving..." : "Save changes"}</Button>
            <Button type="button" variant="outline" disabled={saving} onClick={onCancel}>Cancel</Button>
          </div>
        </form>
      </CardContent>
    </Card>
  )
}

export function ContextForm({ context, onSave, onCancel }: {
  context?: BoundedContext
  onSave: (input: BoundedContextInput) => Promise<void>
  onCancel: () => void
}) {
  const [draft, setDraft] = useState<BoundedContextInput>(context ? { ...context, expectedVersion: context.version ?? 0 } : { name: "", purpose: "", scope: "", exclusions: "", notes: "", reviewStatus: "Draft" })
  const [saving, setSaving] = useState(false)
  const [error, setError] = useState("")
  function change(key: keyof BoundedContextInput, value: string) { setDraft((current) => ({ ...current, [key]: value })) }
  async function submit(event: FormEvent<HTMLFormElement>) {
    event.preventDefault()
    setSaving(true)
    setError("")
    try { await onSave(draft) } catch (reason) { setError((reason as Error).message); setSaving(false) }
  }
  return (
    <Editor title={context ? "Edit bounded context" : "New bounded context"} saving={saving} error={error} onSubmit={submit} onCancel={onCancel}>
      <Field id="context-name" label="Name"><Input id="context-name" autoFocus required maxLength={200} value={draft.name} onChange={(event) => change("name", event.target.value)} /></Field>
      <Field id="context-purpose" label="Purpose"><Textarea id="context-purpose" required rows={4} value={draft.purpose} onChange={(event) => change("purpose", event.target.value)} /></Field>
      <div className="grid min-w-0 gap-5 lg:grid-cols-2">
        <Field id="context-scope" label="Scope"><Textarea id="context-scope" rows={7} value={draft.scope} onChange={(event) => change("scope", event.target.value)} /></Field>
        <Field id="context-exclusions" label="Exclusions"><Textarea id="context-exclusions" rows={7} value={draft.exclusions} onChange={(event) => change("exclusions", event.target.value)} /></Field>
      </div>
      <Field id="context-notes" label="Notes"><Textarea id="context-notes" rows={7} value={draft.notes} onChange={(event) => change("notes", event.target.value)} /></Field>
      <Field id="context-status" label="Review status"><select id="context-status" className={selectClass} value={draft.reviewStatus} onChange={(event) => change("reviewStatus", event.target.value)}>{reviewStatuses.map((status) => <option key={status}>{status}</option>)}</select></Field>
      <p className="text-sm text-muted-foreground">Context approval does not approve its concepts.</p>
    </Editor>
  )
}

export function ConceptForm({ concept, contextName, initialKind = null, member = false, onSave, onCancel }: {
  concept?: Concept
  contextName: string
  initialKind?: ConceptInput["kind"]
  member?: boolean
  onSave: (input: ConceptInput) => Promise<void>
  onCancel: () => void
}) {
  const [draft, setDraft] = useState<ConceptInput>(concept ? { ...concept, expectedVersion: concept.version ?? 0 } : { name: "", definition: "", kind: initialKind, notes: "", reviewStatus: "Draft" })
  const [saving, setSaving] = useState(false)
  const [error, setError] = useState("")
  function change(key: keyof ConceptInput, value: string | null) { setDraft((current) => ({ ...current, [key]: value })) }
  async function submit(event: FormEvent<HTMLFormElement>) {
    event.preventDefault()
    setSaving(true)
    setError("")
    try { await onSave(draft) } catch (reason) { setError((reason as Error).message); setSaving(false) }
  }
  return (
    <Editor title={concept ? `Edit ${concept.name}` : "New concept"} saving={saving} error={error} onSubmit={submit} onCancel={onCancel}>
      <p className="text-sm text-muted-foreground">Bounded context: <span className="text-foreground">{contextName}</span></p>
      <Field id="concept-name" label="Name"><Input id="concept-name" autoFocus required maxLength={200} value={draft.name} onChange={(event) => change("name", event.target.value)} /></Field>
      <Field id="concept-definition" label="Definition"><Textarea id="concept-definition" required rows={4} value={draft.definition} onChange={(event) => change("definition", event.target.value)} /></Field>
      <div className="grid min-w-0 gap-5 sm:grid-cols-2">
        <Field id="concept-kind" label="Classification"><select id="concept-kind" className={selectClass} value={draft.kind ?? ""} onChange={(event) => change("kind", event.target.value || null)}>{!member && <option value="">Unclassified</option>}{conceptKinds.filter((kind) => !member || kind !== "AggregateRoot").map((kind) => <option key={kind} value={kind}>{conceptKindLabel(kind)}</option>)}</select></Field>
        <Field id="concept-status" label="Review status"><select id="concept-status" className={selectClass} value={draft.reviewStatus} onChange={(event) => change("reviewStatus", event.target.value)}>{reviewStatuses.map((status) => <option key={status}>{status}</option>)}</select></Field>
      </div>
      <Field id="concept-notes" label="Notes"><Textarea id="concept-notes" rows={6} value={draft.notes} onChange={(event) => change("notes", event.target.value)} /></Field>
      <p className="text-sm text-muted-foreground">Leave classification open when the boundary is undecided. A draft classification is a proposal.</p>
    </Editor>
  )
}
