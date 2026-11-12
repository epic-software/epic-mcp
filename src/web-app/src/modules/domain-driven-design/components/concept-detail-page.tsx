import { useMemo, useState, type FormEvent, type ReactNode } from "react"
import { ArrowLeft, ArrowUpRight, Link2, Pencil, Plus, Unlink } from "lucide-react"

import { ConceptText } from "@/modules/domain-driven-design/components/concept-definitions"
import { ConceptForm } from "@/modules/domain-driven-design/components/model-forms"
import { ModelWorkspace } from "@/modules/domain-driven-design/components/model-workspace"
import type { FieldActions } from "@/modules/domain-driven-design/components/model-fields-panel"
import { Badge } from "@/components/ui/badge"
import { Button } from "@/components/ui/button"
import { Card, CardContent, CardDescription, CardHeader, CardTitle } from "@/components/ui/card"
import { Input } from "@/components/ui/input"
import { Label } from "@/components/ui/label"
import { describeConceptStructure, type StructureItem } from "@/modules/domain-driven-design/domain/concept-structure"
import type { BoundedContext, Concept, ConceptInput, ConceptRelationship, ConceptRelationshipInput, DomainModel } from "@/modules/domain-driven-design/domain/model"
import { conceptHref, conceptKindLabel, contextHref } from "@/modules/domain-driven-design/lib/model-navigation"

interface ConceptDetailProps extends FieldActions {
  context: BoundedContext
  concept: Concept
  model: DomainModel
  onSaveConcept: (contextId: string, input: ConceptInput, id?: string) => Promise<Concept>
  onCreateMember: (contextId: string, sourceId: string, input: ConceptInput, role: string) => Promise<Concept>
  onSaveRelationship: (contextId: string, sourceId: string, input: ConceptRelationshipInput) => Promise<ConceptRelationship>
  onRemoveRelationship: (contextId: string, sourceId: string, role: string) => Promise<void>
}

function StructureList({ title, items, action }: { title: string; items: StructureItem[]; action?: ReactNode }) {
  return (
    <Card className="min-w-0 shadow-none">
      <CardHeader>
        <div className="flex flex-wrap items-center justify-between gap-3"><CardTitle className="flex items-center gap-2 text-base">{title}<Badge variant="secondary">{items.length}</Badge></CardTitle>{action}</div>
        <CardDescription>{items.filter((item) => item.membership === "Owned").length} owned / {items.filter((item) => item.membership === "Referenced").length} referenced</CardDescription>
      </CardHeader>
      <CardContent>
        {items.length === 0 ? <p className="text-sm text-muted-foreground">No {title.toLowerCase()} modeled here yet.</p> : (
          <ul className="divide-y">
            {items.map((item) => (
              <li key={item.concept.id} className="space-y-2 py-4 first:pt-0 last:pb-0">
                <div className="flex flex-wrap items-center gap-2"><a className="min-w-0 rounded-sm font-medium text-primary underline-offset-4 break-words outline-none hover:underline focus-visible:ring-2 focus-visible:ring-ring" href={conceptHref(item.concept.contextId, item.concept.id)}>{item.concept.name}</a><Badge variant="outline">{item.membership}</Badge><span className="text-xs text-muted-foreground">{item.concept.reviewStatus}</span></div>
                <p className="text-sm leading-6 text-muted-foreground"><ConceptText>{item.concept.definition}</ConceptText></p>
                <p className="text-xs leading-5 break-words text-muted-foreground">Via {item.paths[0]}{item.paths.length > 1 ? ` (+${item.paths.length - 1} other paths)` : ""}</p>
              </li>
            ))}
          </ul>
        )}
      </CardContent>
    </Card>
  )
}

function RelationshipForm({ relationship, concepts, onSave, onCancel }: {
  relationship?: ConceptRelationship
  concepts: Concept[]
  onSave: (input: ConceptRelationshipInput) => Promise<void>
  onCancel: () => void
}) {
  const [draft, setDraft] = useState<ConceptRelationshipInput>(relationship ?? { role: "", targetId: "", kind: "References" })
  const [saving, setSaving] = useState(false)
  const [error, setError] = useState("")
  const selectClass = "h-9 w-full min-w-0 rounded-md border border-input bg-background px-3 text-sm outline-none focus-visible:ring-2 focus-visible:ring-ring"
  async function submit(event: FormEvent<HTMLFormElement>) {
    event.preventDefault()
    setSaving(true)
    setError("")
    try { await onSave(draft) } catch (reason) { setError((reason as Error).message); setSaving(false) }
  }
  return (
    <Card className="border-primary/25 shadow-none"><CardHeader><CardTitle className="text-base">{relationship ? "Edit relationship" : "Link an existing definition"}</CardTitle><CardDescription>Contains defines ownership. References keeps the other definition independent.</CardDescription></CardHeader><CardContent>
      <form onSubmit={submit} className="space-y-5">
        <fieldset disabled={saving} className="grid min-w-0 gap-5 md:grid-cols-3">
          <div className="grid min-w-0 gap-2"><Label htmlFor="relationship-role">Role</Label><Input id="relationship-role" autoFocus required readOnly={Boolean(relationship)} maxLength={120} value={draft.role} onChange={(event) => setDraft({ ...draft, role: event.target.value })} /></div>
          <div className="grid min-w-0 gap-2"><Label htmlFor="relationship-kind">Relationship</Label><select id="relationship-kind" className={selectClass} value={draft.kind} onChange={(event) => setDraft({ ...draft, kind: event.target.value as ConceptRelationshipInput["kind"] })}><option value="Contains">Contains</option><option value="References">References</option></select></div>
          <div className="grid min-w-0 gap-2"><Label htmlFor="relationship-target">Definition</Label><select id="relationship-target" className={selectClass} required value={draft.targetId} onChange={(event) => setDraft({ ...draft, targetId: event.target.value })}><option value="">Choose a definition</option>{concepts.map((item) => <option key={item.id} value={item.id}>{item.name} ({conceptKindLabel(item.kind)})</option>)}</select></div>
        </fieldset>
        {error && <p role="alert" className="text-sm text-destructive">{error}</p>}
        <div className="flex flex-wrap gap-2"><Button disabled={saving} type="submit">{saving ? "Saving..." : "Save relationship"}</Button><Button type="button" disabled={saving} variant="outline" onClick={onCancel}>Cancel</Button></div>
      </form>
    </CardContent></Card>
  )
}

export function ConceptDetailPage({ context, concept, model, onSaveConcept, onCreateMember, onSaveRelationship, onRemoveRelationship, onSaveField, onRemoveField }: ConceptDetailProps) {
  const [editing, setEditing] = useState(false)
  const [memberKind, setMemberKind] = useState<"Entity" | "ValueObject" | null>(null)
  const [relationshipEditor, setRelationshipEditor] = useState<ConceptRelationship | "new" | null>(null)
  const [notice, setNotice] = useState("")
  const [error, setError] = useState("")
  const [removing, setRemoving] = useState(false)
  const structure = useMemo(() => describeConceptStructure(concept.id, model.concepts, model.relationships), [concept.id, model.concepts, model.relationships])
  const diagramConcepts = useMemo(() => [concept, ...structure.map((item) => item.concept)], [concept, structure])
  const outgoing = model.relationships.filter((edge) => edge.sourceId === concept.id)
  const incoming = model.relationships.filter((edge) => edge.targetId === concept.id)
  const contextConcepts = model.concepts.filter((item) => item.contextId === context.id).sort((a, b) => a.name.localeCompare(b.name))
  const busy = editing || memberKind !== null || relationshipEditor !== null || removing
  const canContain = concept.kind !== null
  const canContainEntity = concept.kind === "AggregateRoot" || concept.kind === "Entity"
  function addMember(kind: "Entity" | "ValueObject") { setMemberKind(kind); setNotice(""); window.scrollTo({ top: 0 }) }
  return (
    <div className="w-full">
      <section aria-label="Concept definition header" className="border-b bg-muted/25">
        <div className="mx-auto w-full max-w-[1600px] space-y-6 px-4 py-6 sm:px-8 sm:py-8">
          <a href={`${contextHref(context.id)}/concepts`} className="inline-flex items-center gap-2 rounded-sm text-sm outline-none hover:text-primary focus-visible:ring-2 focus-visible:ring-ring"><ArrowLeft className="size-4" />Back to concepts</a>
          <div className="flex flex-wrap gap-2"><Badge variant="secondary">{conceptKindLabel(concept.kind, concept.reviewStatus === "Draft")}</Badge><Badge variant="outline">{concept.reviewStatus}</Badge><span className="break-all font-mono text-xs text-muted-foreground">{concept.id}</span></div>
          <div className="flex items-start gap-3"><h1 className="min-w-0 text-2xl font-semibold tracking-tight break-words sm:text-3xl">{concept.name}</h1><Button variant="outline" size="icon-sm" aria-label={`Edit ${concept.name}`} disabled={busy} onClick={() => { setEditing(true); setNotice("") }}><Pencil /></Button></div>
          <p className="text-sm text-muted-foreground">{context.name}</p>
        </div>
      </section>
      <div className="mx-auto w-full max-w-[1600px] space-y-6 px-4 py-6 sm:px-8 sm:py-8">
        {notice && <p role="status" className="rounded-lg border bg-secondary p-4 text-sm">{notice}</p>}
        {editing && <ConceptForm concept={concept} contextName={context.name} onCancel={() => setEditing(false)} onSave={async (input) => { await onSaveConcept(context.id, input, concept.id); setEditing(false); setNotice("Definition saved.") }} />}
        {memberKind && <ConceptForm key={memberKind} member initialKind={memberKind} contextName={context.name} onCancel={() => setMemberKind(null)} onSave={async (input) => { await onCreateMember(context.id, concept.id, input, input.name.trim()); setMemberKind(null); setNotice("Member definition and ownership saved.") }} />}
        {relationshipEditor && <RelationshipForm relationship={relationshipEditor === "new" ? undefined : relationshipEditor} concepts={contextConcepts} onCancel={() => setRelationshipEditor(null)} onSave={async (input) => { await onSaveRelationship(context.id, concept.id, input); setRelationshipEditor(null); setNotice("Relationship saved.") }} />}
        <ModelWorkspace concepts={diagramConcepts} model={model} initialId={concept.id} onSaveField={onSaveField} onRemoveField={onRemoveField} />
        <Card className="shadow-none"><CardHeader><CardTitle className="text-base">Definition</CardTitle></CardHeader><CardContent className="space-y-4"><p className="whitespace-pre-line text-sm leading-7"><ConceptText>{concept.definition}</ConceptText></p><p className="text-sm text-muted-foreground">Owned members form this definition's composition. Referenced definitions retain their own boundary; other aggregate roots are listed separately.</p>{incoming.length > 0 && <div className="flex flex-wrap items-center gap-2 text-xs text-muted-foreground"><span>Used by:</span>{[...new Set(incoming.map((edge) => edge.sourceId))].map((id) => { const owner = model.concepts.find((item) => item.id === id)!; return <a key={id} href={conceptHref(context.id, id)} className="rounded-sm text-primary underline outline-none focus-visible:ring-2 focus-visible:ring-ring">{owner.name}</a> })}</div>}</CardContent></Card>
        <details className="rounded-xl border p-5"><summary className="cursor-pointer rounded-sm text-sm font-medium outline-none focus-visible:ring-2 focus-visible:ring-ring">Reachable entities and value objects</summary>
        <div className="mt-5 grid items-start gap-6 xl:grid-cols-2">
          <div className="min-w-0 space-y-6">
            <StructureList title="Entities" items={structure.filter((item) => item.concept.kind === "Entity")} action={canContainEntity && <Button size="sm" variant="outline" disabled={busy} onClick={() => addMember("Entity")}><Plus />Add entity</Button>} />
            {structure.some((item) => item.concept.kind === "AggregateRoot") && <StructureList title="Related aggregate roots" items={structure.filter((item) => item.concept.kind === "AggregateRoot")} />}
            <Card className="shadow-none"><CardContent><details><summary className="cursor-pointer rounded-sm text-sm font-medium outline-none focus-visible:ring-2 focus-visible:ring-ring">Source, fields and invariants</summary><p className="mt-4 whitespace-pre-line break-words text-sm leading-7 text-muted-foreground"><ConceptText>{concept.notes || "Not specified."}</ConceptText></p></details></CardContent></Card>
          </div>
          <StructureList title="Value objects" items={structure.filter((item) => item.concept.kind === "ValueObject")} action={canContain && <Button size="sm" variant="outline" disabled={busy} onClick={() => addMember("ValueObject")}><Plus />Add value object</Button>} />
        </div>
        </details>
        <Card className="min-w-0 shadow-none"><CardHeader><div className="flex flex-wrap items-center justify-between gap-3"><CardTitle className="text-base">Direct relationships</CardTitle><Button variant="outline" size="sm" disabled={busy} onClick={() => { setRelationshipEditor("new"); setNotice(""); window.scrollTo({ top: 0 }) }}><Link2 />Link definition</Button></div><CardDescription>Role names describe the modeled fields. Shared definitions are linked once and reused.</CardDescription></CardHeader><CardContent>
          {error && <p role="alert" className="mb-4 text-sm text-destructive">{error}</p>}
          {outgoing.length === 0 ? <p className="text-sm text-muted-foreground">No direct relationships modeled yet.</p> : <ul className="divide-y">{outgoing.map((edge) => { const target = model.concepts.find((item) => item.id === edge.targetId)!; return <li key={edge.role} className="flex min-w-0 flex-col gap-3 py-4 first:pt-0 last:pb-0 sm:flex-row sm:items-center sm:justify-between"><div className="min-w-0 space-y-2"><p className="break-all font-mono text-xs">{edge.role}</p><div className="flex flex-wrap items-center gap-2 text-sm"><Badge variant="outline">{edge.kind}</Badge><a className="rounded-sm text-primary underline outline-none focus-visible:ring-2 focus-visible:ring-ring" href={conceptHref(context.id, target.id)}>{target.name}</a><ArrowUpRight aria-hidden="true" className="size-3 text-muted-foreground" /></div></div><div className="flex shrink-0 gap-1"><Button size="icon-sm" variant="ghost" disabled={busy} aria-label={`Edit ${edge.role} relationship`} onClick={() => { setRelationshipEditor(edge); window.scrollTo({ top: 0 }) }}><Pencil /></Button><Button size="icon-sm" variant="ghost" disabled={busy} aria-label={`Remove ${edge.role} relationship`} onClick={async () => { setRemoving(true); setError(""); try { await onRemoveRelationship(context.id, concept.id, edge.role); setNotice("Relationship removed. The definition is retained.") } catch (reason) { setError((reason as Error).message) } finally { setRemoving(false) } }}><Unlink /></Button></div></li> })}</ul>}
        </CardContent></Card>
      </div>
    </div>
  )
}
