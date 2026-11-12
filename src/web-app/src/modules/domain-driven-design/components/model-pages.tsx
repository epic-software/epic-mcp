import { useState, type ReactNode } from "react"
import { ArrowRight, BookOpen, Boxes, Check, Fingerprint, List, Network, Pencil, Plus, Search } from "lucide-react"

import { ConceptForm, ContextForm } from "@/modules/domain-driven-design/components/model-forms"
import { ContextWorkflow } from "@/modules/domain-driven-design/components/context-workflow"
import { ModelWorkspace } from "@/modules/domain-driven-design/components/model-workspace"
import type { FieldActions } from "@/modules/domain-driven-design/components/model-fields-panel"
import { ConceptText } from "@/modules/domain-driven-design/components/concept-definitions"
import { Badge } from "@/components/ui/badge"
import { Button } from "@/components/ui/button"
import { Card, CardContent, CardDescription, CardHeader, CardTitle } from "@/components/ui/card"
import { Input } from "@/components/ui/input"
import type { BoundedContext, BoundedContextInput, Concept, ConceptInput, ConceptKind, DomainModel, ReviewStatus } from "@/modules/domain-driven-design/domain/model"
import { describeConceptStructure } from "@/modules/domain-driven-design/domain/concept-structure"
import { conceptHref, conceptKindLabel, contextHref } from "@/modules/domain-driven-design/lib/model-navigation"
import type { ContextWorkflowViewModel } from "@/modules/domain-driven-design/viewmodels/context-workflow"

function Status({ value }: { value: ReviewStatus }) {
  return <Badge variant="outline" className={value === "Approved" ? "border-emerald-200 bg-emerald-50 text-emerald-800 dark:border-emerald-500/25 dark:bg-emerald-500/15 dark:text-emerald-300" : "border-amber-200 bg-amber-50 text-amber-800 dark:border-amber-500/25 dark:bg-amber-500/15 dark:text-amber-300"}><span className={`size-1.5 rounded-full ${value === "Approved" ? "bg-emerald-600 dark:bg-emerald-400" : "bg-amber-500"}`} />{value}</Badge>
}

function PageHeader({ eyebrow, title, description, action }: { eyebrow: string; title: string; description: string; action?: ReactNode }) {
  return (
    <div className="flex flex-col gap-5 sm:flex-row sm:items-start sm:justify-between">
      <div className="min-w-0 space-y-2">
        <p className="text-xs font-medium tracking-widest text-muted-foreground uppercase">{eyebrow}</p>
        <h1 className="text-2xl font-semibold tracking-tight text-balance sm:text-3xl">{title}</h1>
        <p className="max-w-2xl text-sm leading-6 text-muted-foreground">{description}</p>
      </div>
      <div className="shrink-0">{action}</div>
    </div>
  )
}

function Notice({ children }: { children: ReactNode }) {
  return <p role="status" className="flex items-center gap-2 rounded-md border border-emerald-200 bg-emerald-50 px-4 py-3 text-sm text-emerald-900 dark:border-emerald-500/25 dark:bg-emerald-500/15 dark:text-emerald-200"><Check className="size-4 shrink-0" />{children}</p>
}

function EmptyState({ title, description }: { title: string; description: string }) {
  return <div className="rounded-xl border border-dashed p-8 text-center"><BookOpen className="mx-auto mb-3 size-7 text-muted-foreground" /><h2 className="font-medium">{title}</h2><p className="mt-2 text-sm text-muted-foreground">{description}</p></div>
}

export function BoundedContextsPage({ model, onSave }: { model: DomainModel; onSave: (input: BoundedContextInput, id?: string) => Promise<BoundedContext> }) {
  const [creating, setCreating] = useState(false)
  const [query, setQuery] = useState("")
  const contexts = model.boundedContexts.filter((context) => `${context.name} ${context.purpose}`.toLowerCase().includes(query.toLowerCase())).sort((a, b) => a.name.localeCompare(b.name))
  return (
    <div className="mx-auto w-full max-w-6xl space-y-8 px-4 py-6 sm:px-8 sm:py-8">
      <PageHeader eyebrow="Domain model" title="Bounded contexts" description="Define a clear boundary. Give its language a home." action={<Button onClick={() => setCreating(true)} disabled={creating}><Plus />New bounded context</Button>} />
      {creating && <ContextForm onCancel={() => setCreating(false)} onSave={async (input) => { const saved = await onSave(input); window.location.hash = contextHref(saved.id) }} />}
      <div className="flex flex-col gap-3 sm:flex-row sm:items-center sm:justify-between">
        <p className="text-sm text-muted-foreground">{model.boundedContexts.length} bounded {model.boundedContexts.length === 1 ? "context" : "contexts"}</p>
        <div className="relative w-full sm:max-w-xs"><Search aria-hidden="true" className="absolute top-2.5 left-3 size-4 text-muted-foreground" /><Input aria-label="Search bounded contexts" placeholder="Search bounded contexts..." value={query} onChange={(event) => setQuery(event.target.value)} className="pl-9" /></div>
      </div>
      <div className="grid gap-5">
        {contexts.map((context) => {
          const concepts = model.concepts.filter((concept) => concept.contextId === context.id)
          return (
            <Card key={context.id} className="overflow-hidden shadow-none transition-colors hover:border-foreground/25">
              <CardHeader className="gap-4">
                <div className="flex flex-wrap items-center justify-between gap-3"><div className="flex items-center gap-2 text-xs text-muted-foreground"><Boxes className="size-4" /><span className="break-all font-mono">{context.id}</span></div><Status value={context.reviewStatus} /></div>
                <CardTitle className="text-xl leading-7"><a className="rounded-sm outline-none hover:underline focus-visible:ring-2 focus-visible:ring-ring" href={contextHref(context.id)}>{context.name}</a></CardTitle>
                <CardDescription className="line-clamp-3 max-w-4xl leading-6"><ConceptText contextId={context.id}>{context.purpose}</ConceptText></CardDescription>
              </CardHeader>
              <CardContent className="flex flex-wrap items-center justify-between gap-4 border-t pt-5">
                <a href={`${contextHref(context.id)}/concepts`} className="flex items-center gap-2 rounded-sm text-sm outline-none hover:underline focus-visible:ring-2 focus-visible:ring-ring"><BookOpen className="size-4 text-muted-foreground" />{concepts.length} concepts</a>
                <Button asChild variant="outline" size="sm"><a href={contextHref(context.id)}>Open context<ArrowRight /></a></Button>
              </CardContent>
            </Card>
          )
        })}
      </div>
      {contexts.length === 0 && <EmptyState title={query ? "No matching bounded contexts" : "Start with a bounded context"} description={query ? "Try another name or purpose." : "Add a context, then define its concepts."} />}
    </div>
  )
}

function TextCard({ title, text }: { title: string; text: string }) {
  return <Card className="min-w-0 shadow-none"><CardHeader><CardTitle className="text-base">{title}</CardTitle></CardHeader><CardContent><p className="whitespace-pre-line break-words text-sm leading-7 text-muted-foreground"><ConceptText>{text || "Not specified."}</ConceptText></p></CardContent></Card>
}

export function ContextDetailPage({ context, concepts, model, showConcepts, workflow, onSaveContext, onSaveConcept, onSaveField, onRemoveField }: FieldActions & {
  context: BoundedContext
  concepts: Concept[]
  model: DomainModel
  showConcepts: boolean
  workflow?: ContextWorkflowViewModel
  onSaveContext: (input: BoundedContextInput, id?: string) => Promise<BoundedContext>
  onSaveConcept: (contextId: string, input: ConceptInput, id?: string) => Promise<Concept>
}) {
  const [editing, setEditing] = useState(false)
  const [notice, setNotice] = useState("")
  return (
    <div className="w-full">
      <section aria-label="Bounded context header" className="border-b bg-muted/25">
        <div className="mx-auto w-full max-w-[1600px] space-y-6 px-4 pt-6 sm:px-8 sm:pt-8">
          <div className="space-y-4">
            <div className="flex items-start gap-3">
              <h1 className="min-w-0 text-2xl font-semibold tracking-tight break-words sm:text-3xl"><ConceptText>{context.name}</ConceptText></h1>
              <Button variant="outline" size="icon-sm" className="mt-0.5" aria-label="Edit context" title="Edit context" onClick={() => { setEditing(true); setNotice("") }} disabled={editing}><Pencil aria-hidden="true" /></Button>
            </div>
            <div className="flex flex-col gap-4 xl:flex-row xl:items-center xl:justify-between">
              <div className="flex flex-wrap items-center gap-3"><Status value={context.reviewStatus} /><span className="flex min-w-0 items-center gap-2 text-xs text-muted-foreground"><Fingerprint aria-hidden="true" className="size-4 shrink-0" /><span className="break-all font-mono">{context.id}</span></span></div>
              {!showConcepts && <Button asChild className="w-fit"><a href={`${contextHref(context.id)}/concepts`}><BookOpen />View concepts<ArrowRight /></a></Button>}
            </div>
          </div>
          <nav aria-label="Bounded context sections" className="-mb-px flex gap-6 text-sm">
            <a href={contextHref(context.id)} aria-current={!showConcepts ? "page" : undefined} className={`border-b-2 px-1 pb-3 outline-none focus-visible:ring-2 focus-visible:ring-ring ${!showConcepts ? "border-primary font-medium" : "border-transparent text-muted-foreground hover:text-foreground"}`}>Overview</a>
            <a href={`${contextHref(context.id)}/concepts`} aria-current={showConcepts ? "page" : undefined} className={`flex items-center gap-2 border-b-2 px-1 pb-3 outline-none focus-visible:ring-2 focus-visible:ring-ring ${showConcepts ? "border-primary font-medium" : "border-transparent text-muted-foreground hover:text-foreground"}`}>Concepts<Badge variant="secondary">{concepts.length}</Badge></a>
          </nav>
        </div>
      </section>
      <div className="mx-auto w-full max-w-[1600px] space-y-7 px-4 py-6 sm:px-8 sm:py-8">
      {notice && <Notice>{notice}</Notice>}
      {editing && <ContextForm context={context} onCancel={() => setEditing(false)} onSave={async (input) => { await onSaveContext(input, context.id); setEditing(false); setNotice("Bounded context saved.") }} />}
      {showConcepts ? <ConceptsPage context={context} concepts={concepts} model={model} onSave={onSaveConcept} onSaveField={onSaveField} onRemoveField={onRemoveField} /> : (
        <div className="grid gap-5">
          <TextCard title="Purpose" text={context.purpose} />
          {workflow && <ContextWorkflow workflow={workflow} />}
          <div className="grid items-start gap-5 lg:grid-cols-2"><TextCard title="Scope" text={context.scope} /><TextCard title="Exclusions" text={context.exclusions} /></div>
          <Card className="shadow-none"><CardContent><details><summary className="cursor-pointer rounded-sm text-sm font-medium outline-none focus-visible:ring-2 focus-visible:ring-ring">Notes, participants and open questions</summary><p className="mt-5 whitespace-pre-line break-words text-sm leading-7 text-muted-foreground"><ConceptText>{context.notes || "Not specified."}</ConceptText></p></details></CardContent></Card>
        </div>
      )}
      </div>
    </div>
  )
}

function ConceptsPage({ context, concepts, model, onSave, onSaveField, onRemoveField }: FieldActions & { context: BoundedContext; concepts: Concept[]; model: DomainModel; onSave: (contextId: string, input: ConceptInput, id?: string) => Promise<Concept> }) {
  const [editor, setEditor] = useState<Concept | "new" | null>(null)
  const [query, setQuery] = useState("")
  const [notice, setNotice] = useState("")
  const [kind, setKind] = useState<ConceptKind | "All">("All")
  const [view, setView] = useState<"model" | "list">("model")
  const filtered = concepts.filter((concept) => (kind === "All" || concept.kind === kind) && `${concept.name} ${concept.definition} ${concept.notes}`.toLowerCase().includes(query.toLowerCase())).sort((a, b) => a.name.localeCompare(b.name))
  const visibleIds = new Set(filtered.flatMap((concept) => [concept.id, ...describeConceptStructure(concept.id, model.concepts, model.relationships).map((item) => item.concept.id)]))
  const diagramConcepts = concepts.filter((concept) => visibleIds.has(concept.id))
  return (
    <section className="space-y-6" aria-labelledby="concepts-heading">
      <div className="flex flex-col gap-4 sm:flex-row sm:items-center sm:justify-between"><div className="space-y-1"><h2 id="concepts-heading" className="text-xl font-semibold tracking-tight">Concepts</h2><p className="text-sm text-muted-foreground">Shared language, with classification where the design supports it.</p></div><Button disabled={editor !== null} onClick={() => { setEditor("new"); setNotice("") }}><Plus />New concept</Button></div>
      {notice && <Notice>{notice}</Notice>}
      {editor !== null && <ConceptForm key={editor === "new" ? "new" : editor.id} concept={editor === "new" ? undefined : editor} contextName={context.name} onCancel={() => setEditor(null)} onSave={async (input) => { await onSave(context.id, input, editor === "new" ? undefined : editor.id); setEditor(null); setNotice("Concept saved.") }} />}
      <div role="group" aria-label="Filter concept classifications" className="flex flex-wrap gap-2">{(["All", "AggregateRoot", "Entity", "ValueObject"] as const).map((value) => <Button key={value} variant={kind === value ? "secondary" : "ghost"} size="sm" aria-pressed={kind === value} onClick={() => setKind(value)}>{value === "All" ? "All concepts" : value === "AggregateRoot" ? "Aggregate roots" : value === "Entity" ? "Entities" : "Value objects"}<Badge variant="outline">{concepts.filter((concept) => value === "All" || concept.kind === value).length}</Badge></Button>)}</div>
      <div className="flex flex-col gap-3 sm:flex-row sm:items-center sm:justify-between"><p className="text-sm text-muted-foreground">{concepts.length} concepts <span aria-hidden="true">/</span> {concepts.filter((concept) => concept.kind === null).length} unclassified</p><div className="relative w-full sm:max-w-xs"><Search aria-hidden="true" className="absolute top-2.5 left-3 size-4 text-muted-foreground" /><Input aria-label="Search concepts" placeholder="Search concepts..." className="pl-9" value={query} onChange={(event) => setQuery(event.target.value)} /></div></div>
      <div role="group" aria-label="Concept view" className="flex items-center gap-1"><Button size="sm" variant={view === "model" ? "secondary" : "ghost"} aria-pressed={view === "model"} onClick={() => setView("model")}><Network />Model</Button><Button size="sm" variant={view === "list" ? "secondary" : "ghost"} aria-pressed={view === "list"} onClick={() => setView("list")}><List />List</Button>{view === "model" && <p className="ml-2 text-xs text-muted-foreground">Includes dependencies of matching definitions.</p>}</div>
      {view === "model" ? <ModelWorkspace concepts={diagramConcepts} model={model} onSaveField={onSaveField} onRemoveField={onRemoveField} /> : <div className="grid items-start gap-4 xl:grid-cols-2">
        {filtered.map((concept) => (
          <Card key={concept.id} className="min-w-0 shadow-none">
            <CardHeader className="gap-3"><div className="flex items-start justify-between gap-3"><CardTitle className="break-words text-base leading-6"><ConceptText>{concept.name}</ConceptText></CardTitle><Button variant="ghost" size="icon-sm" aria-label={`Edit ${concept.name}`} disabled={editor !== null} onClick={() => { setEditor(concept); setNotice(""); window.scrollTo({ top: 0, behavior: "instant" }) }}><Pencil /></Button></div><div className="flex flex-wrap gap-2"><Badge variant="secondary">{conceptKindLabel(concept.kind, concept.reviewStatus === "Draft")}</Badge><Status value={concept.reviewStatus} /></div></CardHeader>
            <CardContent className="space-y-4"><p className="whitespace-pre-line break-words text-sm leading-6"><ConceptText>{concept.definition}</ConceptText></p><Button asChild variant="outline" size="sm"><a href={conceptHref(context.id, concept.id)} aria-label={`Open ${concept.name}`}>Open definition<ArrowRight /></a></Button><details className="border-t pt-3"><summary className="cursor-pointer rounded-sm text-xs font-medium text-muted-foreground outline-none focus-visible:ring-2 focus-visible:ring-ring">Notes and source</summary><p className="mt-3 whitespace-pre-line break-words text-sm leading-6 text-muted-foreground"><ConceptText>{concept.notes || "Not specified."}</ConceptText></p><p className="mt-3 break-all font-mono text-xs text-muted-foreground">{concept.id}</p></details></CardContent>
          </Card>
        ))}
      </div>}
      {filtered.length === 0 && <EmptyState title={query ? "No matching concepts" : "Define the first concept"} description={query ? "Try another term or clear your search." : "Add a term and explain what it means inside this bounded context."} />}
    </section>
  )
}
