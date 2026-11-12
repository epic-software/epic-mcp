import { useState, type FormEvent } from "react"
import { ArrowUpRight, ChevronRight, Plus, Save, Trash2 } from "lucide-react"

import { ConceptText } from "@/modules/domain-driven-design/components/concept-definitions"
import { Badge } from "@/components/ui/badge"
import { Button } from "@/components/ui/button"
import { Input } from "@/components/ui/input"
import { Label } from "@/components/ui/label"
import { Textarea } from "@/components/ui/textarea"
import type { Concept, ConceptField, ConceptFieldInput, DomainModel } from "@/modules/domain-driven-design/domain/model"
import { conceptHref, conceptKindLabel } from "@/modules/domain-driven-design/lib/model-navigation"

export interface FieldActions {
  onSaveField: (contextId: string, conceptId: string, input: ConceptFieldInput, id?: string) => Promise<ConceptField>
  onRemoveField: (contextId: string, conceptId: string, id: string) => Promise<void>
}

function FieldEditor({ field, onSave, onCancel }: { field?: ConceptField; onSave: (input: ConceptFieldInput) => Promise<void>; onCancel: () => void }) {
  const [draft, setDraft] = useState<ConceptFieldInput>(field ? { ...field, expectedVersion: field.version ?? 0 } : { name: "", dataType: "", required: false, notes: "" })
  const [saving, setSaving] = useState(false)
  const [error, setError] = useState("")
  async function submit(event: FormEvent<HTMLFormElement>) {
    event.preventDefault()
    setSaving(true)
    setError("")
    try { await onSave(draft) } catch (reason) { setError((reason as Error).message); setSaving(false) }
  }
  return (
    <form onSubmit={submit} className="space-y-4 rounded-lg border bg-background p-3">
      <h4 className="text-sm font-medium">{field ? "Edit field" : "New field"}</h4>
      <fieldset disabled={saving} className="grid min-w-0 gap-4">
        <div className="grid gap-2"><Label htmlFor="field-name">Field name</Label><Input id="field-name" required autoFocus maxLength={200} value={draft.name} onChange={(event) => setDraft({ ...draft, name: event.target.value })} /></div>
        <div className="grid gap-2"><Label htmlFor="field-type">Data type</Label><Input id="field-type" required maxLength={120} placeholder="e.g. string, uuid, datetime" value={draft.dataType} onChange={(event) => setDraft({ ...draft, dataType: event.target.value })} /></div>
        <label className="flex items-center gap-2 text-sm"><input type="checkbox" className="size-4 accent-primary" checked={draft.required} onChange={(event) => setDraft({ ...draft, required: event.target.checked })} />Required field</label>
        <div className="grid gap-2"><Label htmlFor="field-notes">Notes and constraints</Label><Textarea id="field-notes" rows={3} value={draft.notes} onChange={(event) => setDraft({ ...draft, notes: event.target.value })} /></div>
      </fieldset>
      {error && <p role="alert" className="text-sm text-destructive">{error}</p>}
      <div className="flex flex-wrap gap-2"><Button size="sm" disabled={saving}><Save />{saving ? "Saving..." : "Save field"}</Button><Button type="button" size="sm" variant="outline" disabled={saving} onClick={onCancel}>Cancel</Button></div>
    </form>
  )
}

export function ModelFieldsPanel({ concept, model, onSelect, onSaveField, onRemoveField }: FieldActions & { concept: Concept; model: DomainModel; onSelect: (id: string) => void }) {
  const [editor, setEditor] = useState<ConceptField | "new" | null>(null)
  const [removing, setRemoving] = useState(false)
  const [notice, setNotice] = useState("")
  const [error, setError] = useState("")
  const fields = model.fields.filter((field) => field.conceptId === concept.id).sort((a, b) => a.name.localeCompare(b.name))
  const relationships = model.relationships.filter((edge) => edge.sourceId === concept.id)
  const busy = removing || editor !== null
  return (
    <div className="min-w-0 space-y-5 p-4 sm:p-5">
      <div className="space-y-3">
        <div className="flex flex-wrap gap-2"><Badge variant="secondary">{conceptKindLabel(concept.kind)}</Badge><Badge variant="outline">{concept.reviewStatus}</Badge></div>
        <h3 className="text-lg font-semibold break-words">{concept.name}</h3>
        <p className="text-sm leading-6 text-muted-foreground"><ConceptText>{concept.definition}</ConceptText></p>
        <Button asChild variant="outline" size="sm"><a href={conceptHref(concept.contextId, concept.id)}>Open definition<ArrowUpRight /></a></Button>
      </div>
      <section aria-label={`${concept.name} fields`} className="space-y-3 border-t pt-5">
        <div className="flex items-center justify-between gap-2"><h4 className="text-sm font-semibold">Fields <span className="font-normal text-muted-foreground">{fields.length}</span></h4><Button size="sm" variant="ghost" disabled={busy} onClick={() => { setEditor("new"); setNotice(""); setError("") }}><Plus />Add field</Button></div>
        {notice && <p role="status" className="text-sm text-muted-foreground">{notice}</p>}
        {error && <p role="alert" className="text-sm text-destructive">{error}</p>}
        {editor !== null && <FieldEditor key={editor === "new" ? "new" : editor.id} field={editor === "new" ? undefined : editor} onCancel={() => setEditor(null)} onSave={async (input) => { await onSaveField(concept.contextId, concept.id, input, editor === "new" ? undefined : editor.id); setEditor(null); setNotice("Field saved.") }} />}
        {fields.length === 0 && editor === null && <p className="rounded-lg border border-dashed p-4 text-sm leading-6 text-muted-foreground">No fields modeled yet. Add the fields this definition needs.</p>}
        <div className="divide-y">{fields.map((field) => <details key={field.id} className="group py-3"><summary className="flex cursor-pointer list-none items-center gap-2 rounded-sm text-sm outline-none focus-visible:ring-2 focus-visible:ring-ring"><ChevronRight className="size-3.5 shrink-0 transition-transform group-open:rotate-90" /><span className="min-w-0 flex-1 break-all font-mono text-xs">{field.name}</span><span className="max-w-28 truncate text-xs text-muted-foreground" title={field.dataType}>{field.dataType}</span></summary><div className="mt-3 space-y-3 pl-5"><p className="text-xs text-muted-foreground">{field.required ? "Required" : "Optional"} / <span className="break-all">{field.dataType}</span></p><p className="whitespace-pre-line text-sm leading-6 break-words"><ConceptText>{field.notes || "No constraints recorded."}</ConceptText></p><div className="flex gap-2"><Button size="sm" variant="outline" disabled={busy} onClick={() => { setEditor(field); setNotice("") }}>Edit field</Button><Button size="icon-sm" variant="ghost" disabled={busy} aria-label={`Delete ${field.name} field`} onClick={async () => { setRemoving(true); setError(""); try { await onRemoveField(concept.contextId, concept.id, field.id); setNotice("Field removed.") } catch (reason) { setError((reason as Error).message) } finally { setRemoving(false) } }}><Trash2 /></Button></div></div></details>)}</div>
      </section>
      <section className="space-y-3 border-t pt-5" aria-label={`${concept.name} relationships`}>
        <h4 className="text-sm font-semibold">Relationships <span className="font-normal text-muted-foreground">{relationships.length}</span></h4>
        {relationships.length === 0 && <p className="text-sm text-muted-foreground">No outgoing relationships.</p>}
        {relationships.map((edge) => { const target = model.concepts.find((item) => item.id === edge.targetId); return target && <details key={edge.role} className="group rounded-lg border p-3"><summary className="flex cursor-pointer list-none items-center gap-2 rounded-sm outline-none focus-visible:ring-2 focus-visible:ring-ring"><ChevronRight className="size-3.5 shrink-0 transition-transform group-open:rotate-90" /><span className="min-w-0 break-all font-mono text-xs">{edge.role}</span></summary><div className="mt-3 space-y-2 pl-5"><Badge variant="outline">{edge.kind}</Badge><button type="button" className="block rounded-sm text-left text-sm text-primary underline underline-offset-4 outline-none focus-visible:ring-2 focus-visible:ring-ring" onClick={() => onSelect(target.id)}>{target.name}</button></div></details> })}
      </section>
      <details className="border-t pt-4"><summary className="cursor-pointer rounded-sm text-sm text-muted-foreground outline-none focus-visible:ring-2 focus-visible:ring-ring">Source and invariants</summary><p className="mt-3 whitespace-pre-line text-sm leading-6 break-words text-muted-foreground"><ConceptText>{concept.notes || "Not specified."}</ConceptText></p></details>
    </div>
  )
}
