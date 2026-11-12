import { useEffect, useMemo, useRef, useState, type ReactNode } from "react"
import { ArrowLeft, ArrowRight, BookOpen, Check, CircleAlert, CircleCheck, CircleX, CornerDownRight, FileText, Fingerprint, Flag, GitBranch, Hash, History, Info, Layers, Lightbulb, ListChecks, ListOrdered, MessageCircleQuestion, Route, Search, ShieldCheck, Target, Users, Workflow, Zap, type LucideIcon } from "lucide-react"

import { ConceptText } from "@/modules/domain-driven-design/components/concept-definitions"
import { Tabs, TabsContent, TabsList, TabsTrigger } from "@/components/ui/tabs"
import { contextHref } from "@/modules/domain-driven-design/lib/model-navigation"
import { Alert, AlertDescription, AlertTitle } from "@/components/ui/alert"
import { Badge } from "@/components/ui/badge"
import { Button } from "@/components/ui/button"
import { Card, CardContent, CardHeader, CardTitle } from "@/components/ui/card"
import { Input } from "@/components/ui/input"
import { Progress } from "@/components/ui/progress"
import { calculateReadingProgress, filterScenarios, selectActiveScenario } from "@/modules/domain-driven-design/lib/scenario-navigation"
import { cn } from "@/lib/utils"
import type { ProcessScenariosViewModel, ScenarioViewModel } from "@/modules/domain-driven-design/viewmodels/process-scenarios"

const stepIcons: Record<string, LucideIcon> = {
  "identify-review-subject": Fingerprint,
  "raise-flag": Flag,
  "accept-flag": CircleCheck,
  "dismiss-flag": CircleX,
}

function TextList({ items, ordered = false }: { items: string[]; ordered?: boolean }) {
  const List = ordered ? "ol" : "ul"
  return (
    <List className="space-y-3 text-sm leading-6 text-muted-foreground">
      {items.map((item, index) => (
        <li key={item} className="flex items-start gap-2.5">
          {ordered
            ? <span aria-hidden="true" className="mt-0.5 flex size-5 shrink-0 items-center justify-center rounded-md border border-primary/15 bg-primary/5 text-[10px] font-semibold text-primary">{index + 1}</span>
            : <span aria-hidden="true" className="mt-2.5 size-1.5 shrink-0 rounded-full bg-primary/45" />}
          <span><ConceptText>{item}</ConceptText></span>
        </li>
      ))}
    </List>
  )
}

function ScenarioField({ title, icon: Icon, count, children }: { title: string; icon: LucideIcon; count?: number; children: ReactNode }) {
  return (
    <div className="space-y-3">
      <div className="flex items-center gap-2">
        <Icon aria-hidden="true" className="size-4 shrink-0 text-primary" />
        <h5 className="text-sm font-semibold">{title}</h5>
        {count !== undefined && <span className="flex size-5 items-center justify-center rounded-md bg-muted text-[10px] font-semibold text-muted-foreground">{count}</span>}
      </div>
      {children}
    </div>
  )
}

function ScenarioOutcomes({ scenario }: { scenario: ScenarioViewModel }) {
  return (
    <div className="space-y-3">
      <Alert role="group" aria-labelledby={`${scenario.id}-success-title`} className="rounded-xl border-scenario-border bg-scenario-panel text-scenario-foreground">
        <CircleCheck aria-hidden="true" className="text-primary" />
        <AlertTitle id={`${scenario.id}-success-title`} className="line-clamp-none leading-5"><h5>Successful outcome</h5></AlertTitle>
        <AlertDescription className="mt-3 block w-full text-inherit">
          <ul className="space-y-2.5">{scenario.successfulOutcome.map((fact) => <li key={fact} className="flex items-start gap-2 text-sm leading-6"><Check aria-hidden="true" className="mt-1 size-4 shrink-0 text-primary" /><span><ConceptText>{fact}</ConceptText></span></li>)}</ul>
        </AlertDescription>
      </Alert>
      <Alert role="group" aria-labelledby={`${scenario.id}-alternatives-title`} className="rounded-xl border-scenario-border bg-scenario-panel text-scenario-foreground">
        <GitBranch aria-hidden="true" className="text-primary" />
        <AlertTitle id={`${scenario.id}-alternatives-title`} className="line-clamp-none leading-5"><h5>Unsuccessful or alternative outcomes</h5></AlertTitle>
        <AlertDescription className="mt-3 block w-full space-y-4 text-inherit">
          {scenario.alternativeOutcomes.map((alternative) => <div key={alternative.title} className="space-y-1.5 border-l-2 border-scenario-border pl-3"><p className="text-sm font-medium"><ConceptText>{alternative.title}</ConceptText></p><p className="text-sm leading-6"><ConceptText>{alternative.outcome}</ConceptText></p>{alternative.unresolved && <p className="flex items-start gap-1.5 text-xs leading-5 text-scenario-muted"><CircleAlert aria-hidden="true" className="mt-1 size-3 shrink-0" /><span><span className="font-medium">Open: </span><ConceptText>{alternative.unresolved}</ConceptText></span></p>}</div>)}
        </AlertDescription>
      </Alert>
    </div>
  )
}

function ScenarioDetails({ scenario, number }: { scenario: ScenarioViewModel; number: number }) {
  const headingId = `scenario-${scenario.id}-heading`
  const Icon = stepIcons[scenario.id] ?? BookOpen
  return (
    <section id={`scenario-${scenario.id}`} data-scenario-id={scenario.id} aria-labelledby={headingId} tabIndex={-1} className="scroll-mt-[calc(var(--app-header-height)+10rem)] sm:scroll-mt-[calc(var(--app-header-height)+9rem)] space-y-4 rounded-xl outline-none focus-visible:ring-2 focus-visible:ring-ring focus-visible:ring-offset-4 focus-visible:ring-offset-background">
      <div className="flex items-center gap-3">
        <span aria-hidden="true" className="flex size-11 shrink-0 items-center justify-center rounded-xl border border-primary/15 bg-primary/8 text-primary"><Icon className="size-5" /></span>
        <div className="min-w-0 flex-1 space-y-1">
          <p className="text-[10px] font-semibold tracking-[0.16em] text-primary uppercase">Scenario {String(number).padStart(2, "0")}</p>
          <h3 id={headingId} className="text-lg leading-6 font-semibold text-balance"><ConceptText>{scenario.title}</ConceptText></h3>
        </div>
        <Badge variant="outline" className="shrink-0 gap-1.5 border-primary/20 bg-primary/8 text-primary"><span aria-hidden="true" className="size-1.5 rounded-full bg-primary/70" />Draft</Badge>
      </div>
      <p className="flex items-start gap-1.5 font-mono text-[11px] break-all text-muted-foreground"><Hash aria-hidden="true" className="size-3.5 shrink-0 opacity-60" />{scenario.id}</p>
      <Tabs defaultValue="scenario">
        <TabsList aria-label={`${scenario.title} sections`} className="grid w-full grid-cols-3 sm:w-fit">
          <TabsTrigger value="scenario" className="px-2 [&_svg]:hidden sm:px-3 sm:[&_svg]:block"><Layers aria-hidden="true" />Scenario</TabsTrigger>
          <TabsTrigger value="questions" className="px-2 [&_svg]:hidden sm:px-3 sm:[&_svg]:block"><MessageCircleQuestion aria-hidden="true" />Questions<span className="hidden rounded bg-primary/8 px-1.5 text-[10px] text-primary sm:inline">{scenario.openQuestions.length}</span></TabsTrigger>
          <TabsTrigger value="changelog" className="px-2 [&_svg]:hidden sm:px-3 sm:[&_svg]:block"><History aria-hidden="true" />Changelog</TabsTrigger>
        </TabsList>
        <TabsContent value="scenario" data-scenario-panel="">
          <Card data-scenario-card="" className="min-w-0 gap-0 overflow-hidden py-0 shadow-xs">
            <div className="grid divide-y lg:grid-cols-2 lg:divide-x lg:divide-y-0">
              <div className="min-w-0">
                <CardHeader className="grid-rows-1 gap-0 border-b px-5 py-4">
                  <CardTitle className="flex items-center gap-2.5"><span className="flex size-7 items-center justify-center rounded-lg border border-primary/10 bg-background text-primary"><Target aria-hidden="true" className="size-4" /></span><h4 className="text-sm">Business purpose</h4></CardTitle>
                </CardHeader>
                <CardContent className="space-y-6 p-5">
                  <blockquote className="rounded-r-lg border-l-[3px] border-primary/60 bg-primary/5 px-4 py-3 text-sm leading-7 text-foreground/85"><ConceptText>{scenario.businessPurpose}</ConceptText></blockquote>
                  <ScenarioField title="Triggers" icon={Zap}><p className="text-sm leading-6 text-muted-foreground"><ConceptText>{scenario.interaction.trigger}</ConceptText></p></ScenarioField>
                  <ScenarioField title="Participants" icon={Users}><p className="text-sm leading-6 text-muted-foreground"><ConceptText>{scenario.interaction.participant}</ConceptText></p></ScenarioField>
                  <div className="border-t pt-5">
                    <ScenarioField title="Interaction" icon={Workflow}>
                      <div className="space-y-2.5 rounded-lg bg-muted/40 p-3.5"><p className="flex items-center gap-1.5 text-xs font-medium"><Info aria-hidden="true" className="size-3.5 text-muted-foreground" />Information used</p><TextList items={scenario.interaction.informationUsed} /></div>
                      <div className="space-y-3 pt-1"><p className="flex items-center gap-1.5 text-xs font-medium"><ListOrdered aria-hidden="true" className="size-3.5 text-muted-foreground" />Actions and decisions</p><TextList ordered items={scenario.interaction.actions} /></div>
                    </ScenarioField>
                  </div>
                </CardContent>
              </div>
              <div data-scenario-outcomes="" className="min-w-0 bg-scenario-surface text-scenario-foreground [--muted-foreground:var(--scenario-muted)]">
                <CardHeader className="grid-rows-1 gap-0 border-b border-scenario-border px-5 py-4">
                  <CardTitle className="flex items-center gap-2.5"><span className="flex size-7 items-center justify-center rounded-lg border border-primary/10 bg-background text-primary"><ShieldCheck aria-hidden="true" className="size-4" /></span><h4 className="text-sm">Preconditions & outcomes</h4></CardTitle>
                </CardHeader>
                <CardContent className="space-y-6 p-5">
                  <ScenarioField title="Preconditions" icon={ListChecks}><p className="text-xs text-muted-foreground">Confirmed starting facts</p><TextList items={scenario.startingFacts.preconditions} /></ScenarioField>
                  <div className="rounded-lg border border-scenario-border bg-scenario-panel p-3.5">
                    <ScenarioField title="Assumptions" icon={Lightbulb}>{scenario.startingFacts.assumptions.length ? <TextList items={scenario.startingFacts.assumptions} /> : <p className="text-sm text-muted-foreground">No assumptions recorded.</p>}</ScenarioField>
                  </div>
                  <ScenarioOutcomes scenario={scenario} />
                </CardContent>
              </div>
            </div>
          </Card>
        </TabsContent>
        <TabsContent value="questions" data-scenario-panel="">
          <Card className="gap-0 py-0 shadow-xs">
            <CardHeader className="grid-rows-1 gap-0 border-b px-5 py-4"><CardTitle className="flex items-center gap-2 text-sm"><MessageCircleQuestion aria-hidden="true" className="size-4 text-primary" /><h4>Open questions</h4><Badge variant="secondary">{scenario.openQuestions.length}</Badge></CardTitle></CardHeader>
            <CardContent className="space-y-4 p-5">
              {scenario.openQuestions.map((question) => <div key={question.question} className="space-y-2 rounded-lg border bg-muted/20 p-4"><p className="text-sm leading-6 font-medium"><ConceptText>{question.question}</ConceptText></p><p className="flex items-start gap-1.5 text-xs leading-5 text-muted-foreground"><CornerDownRight aria-hidden="true" className="mt-0.5 size-3.5 shrink-0 text-primary/70" /><span><span className="font-medium">Blocks: </span><ConceptText>{question.blocks}</ConceptText></span></p></div>)}
              {!scenario.openQuestions.length && <p className="text-sm text-muted-foreground">No open questions recorded.</p>}
            </CardContent>
          </Card>
        </TabsContent>
        <TabsContent value="changelog" data-scenario-panel="">
          <Card className="shadow-xs"><CardContent className="flex flex-col items-center gap-3 py-5 text-center"><span className="flex size-10 items-center justify-center rounded-xl bg-primary/8 text-primary"><History aria-hidden="true" className="size-5" /></span><h4 className="text-sm font-semibold">No changes recorded</h4><p className="max-w-md text-sm leading-6 text-muted-foreground">The source snapshot contains no recorded change history for this scenario.</p></CardContent></Card>
        </TabsContent>
      </Tabs>
      <p className="flex items-start gap-2 text-xs leading-5 text-muted-foreground"><FileText aria-hidden="true" className="mt-0.5 size-3.5 shrink-0" /><span>Source context, sections {scenario.sourceSections}.</span></p>
    </section>
  )
}

function ProgressPanel({ scenarios, activeIndex, progress, onSelect }: { scenarios: ScenarioViewModel[]; activeIndex: number; progress: number; onSelect: (id: string) => void }) {
  return (
    <nav aria-label="Scenario progress" className="w-full max-w-2xl overflow-hidden rounded-xl border bg-card shadow-xs">
      <div className="space-y-2.5 border-b bg-primary/5 p-4 sm:p-5">
        <div className="flex items-center justify-between gap-3"><h3 className="flex items-center gap-2 text-sm font-semibold"><Route aria-hidden="true" className="size-4 text-primary" />Progress</h3><span className="rounded-md bg-background px-2 py-0.5 text-xs font-semibold text-primary tabular-nums">{progress}%</span></div>
        <Progress value={progress} aria-label="Scenario reading progress" aria-valuetext={`${progress}% reading progress`} className="h-1.5 bg-primary/10" />
        <div className="flex justify-between gap-2 text-[11px] text-muted-foreground"><span>{activeIndex + 1} of {scenarios.length} scenarios</span><span>Reading position</span></div>
      </div>
      <div className="space-y-4 p-3 sm:p-5">
        <ol className="space-y-1">
          {scenarios.map((scenario, index) => {
            const Icon = stepIcons[scenario.id] ?? BookOpen
            const active = index === activeIndex
            return (
              <li key={scenario.id} className="relative">
                {index < scenarios.length - 1 && <span aria-hidden="true" className="pointer-events-none absolute top-12 -bottom-3 left-[1.625rem] w-px bg-border" />}
                <button type="button" aria-label={`${index + 1}. ${scenario.title}`} aria-controls={`scenario-${scenario.id}`} aria-current={active ? "step" : undefined} onClick={() => onSelect(scenario.id)} className={cn("group relative flex w-full cursor-pointer items-center justify-start gap-3 rounded-lg p-2 text-left outline-none transition-colors focus-visible:ring-2 focus-visible:ring-ring", active ? "bg-primary/8" : "hover:bg-muted/60")}>
                  <span className={cn("flex size-9 shrink-0 items-center justify-center rounded-full border transition-colors", active ? "border-primary bg-primary text-primary-foreground shadow-xs" : "border-border bg-card text-muted-foreground group-hover:border-primary/40 group-hover:text-primary")}><Icon aria-hidden="true" className="size-4" /></span>
                  <span className="min-w-0 space-y-1"><span className={cn("block text-[9px] font-semibold tracking-[0.14em] uppercase", active ? "text-primary" : "text-muted-foreground")}>Step {index + 1}</span><span className={cn("block text-xs leading-5 font-medium", active ? "text-foreground" : "text-muted-foreground group-hover:text-foreground")}>{scenario.title}</span></span>
                </button>
              </li>
            )
          })}
        </ol>
        <p className="flex gap-2 rounded-lg bg-muted/50 p-3 text-[11px] leading-5 text-muted-foreground"><GitBranch aria-hidden="true" className="mt-0.5 size-3.5 shrink-0 text-primary" /><span>Acceptance and dismissal are alternative paths.</span></p>
        <div className="flex gap-2 border-t pt-3"><Button variant="outline" size="sm" className="flex-1 bg-transparent text-xs" disabled={activeIndex === 0} onClick={() => onSelect(scenarios[activeIndex - 1].id)}><ArrowLeft aria-hidden="true" />Previous</Button><Button variant="outline" size="sm" className="flex-1 bg-transparent text-xs" disabled={activeIndex === scenarios.length - 1} onClick={() => onSelect(scenarios[activeIndex + 1].id)}>Next<ArrowRight aria-hidden="true" /></Button></div>
      </div>
    </nav>
  )
}

function OverviewMetric({ icon: Icon, label, value }: { icon: LucideIcon; label: string; value: number }) {
  return (
    <div className="flex min-w-0 items-center gap-3 px-3 py-3 sm:px-5">
      <span className="hidden size-9 shrink-0 items-center justify-center rounded-lg border border-primary/10 bg-primary/5 text-primary sm:flex"><Icon aria-hidden="true" className="size-4" /></span>
      <div className="min-w-0"><p className="text-xl leading-7 font-semibold tracking-tight tabular-nums">{value}</p><p className="text-[11px] leading-4 text-muted-foreground sm:text-xs">{label}</p></div>
    </div>
  )
}

export function ProcessScenariosPage({ title, viewModel }: { title: string; viewModel: ProcessScenariosViewModel }) {
  const [query, setQuery] = useState("")
  const [pageTab, setPageTab] = useState("scenarios")
  const [progress, setProgress] = useState(0)
  const [activeId, setActiveId] = useState<string | undefined>(viewModel.scenarios[0]?.id)
  const scenarios = useMemo(() => filterScenarios(viewModel.scenarios, query), [viewModel.scenarios, query])
  const activeIndex = Math.max(0, scenarios.findIndex((scenario) => scenario.id === activeId))
  const contentRef = useRef<HTMLDivElement>(null)
  const tabBarRef = useRef<HTMLDivElement>(null)
  const readingScroll = useRef(0)
  const pendingScenario = useRef<string | undefined>(undefined)

  useEffect(() => {
    if (pageTab !== "scenarios") return
    let frame = 0
    function update() {
      frame = 0
      readingScroll.current = window.scrollY
      const positions = Array.from(contentRef.current?.querySelectorAll<HTMLElement>("[data-scenario-id]") ?? []).map((section) => {
        const bounds = section.getBoundingClientRect()
        return { id: section.dataset.scenarioId!, top: bounds.top, bottom: bounds.bottom }
      })
      const activationTop = (tabBarRef.current?.getBoundingClientRect().bottom ?? 56) + 16
      const atBottom = Math.ceil(window.scrollY + window.innerHeight) >= document.documentElement.scrollHeight - 2
      // Scroll alignment can land on a fractional pixel below the activation line.
      setActiveId(selectActiveScenario(positions, activationTop + 1, atBottom))
      setProgress(calculateReadingProgress(positions, activationTop, atBottom))
    }
    function schedule() { if (!frame) frame = window.requestAnimationFrame(update) }
    const resize = new ResizeObserver(schedule)
    if (contentRef.current) resize.observe(contentRef.current)
    if (tabBarRef.current) resize.observe(tabBarRef.current)
    window.addEventListener("scroll", schedule, { passive: true })
    window.addEventListener("resize", schedule)
    schedule()
    return () => { window.cancelAnimationFrame(frame); resize.disconnect(); window.removeEventListener("scroll", schedule); window.removeEventListener("resize", schedule) }
  }, [scenarios, pageTab])

  useEffect(() => {
    const stickyTop = tabBarRef.current ? Number.parseFloat(window.getComputedStyle(tabBarRef.current).top) : 56
    if (pageTab !== "scenarios") {
      const top = window.scrollY + (tabBarRef.current?.getBoundingClientRect().top ?? stickyTop) - stickyTop
      window.scrollTo({ top: Math.max(0, top), behavior: "auto" })
      return
    }
    const id = pendingScenario.current
    pendingScenario.current = undefined
    const section = id && Array.from(contentRef.current?.querySelectorAll<HTMLElement>("[data-scenario-id]") ?? []).find((item) => item.dataset.scenarioId === id)
    if (section) {
      const offset = stickyTop + (tabBarRef.current?.getBoundingClientRect().height ?? 0) + 16
      window.scrollTo({ top: Math.max(0, window.scrollY + section.getBoundingClientRect().top - offset), behavior: "auto" })
      section.focus({ preventScroll: true })
      setActiveId(id)
    } else window.scrollTo({ top: readingScroll.current, behavior: "auto" })
  }, [pageTab])

  function changePageTab(value: string) {
    if (pageTab === "scenarios") readingScroll.current = window.scrollY
    setPageTab(value)
  }

  function selectScenario(id: string) {
    pendingScenario.current = id
    setPageTab("scenarios")
  }

  const alternativeCount = viewModel.scenarios.reduce((total, scenario) => total + scenario.alternativeOutcomes.length, 0)
  const questionCount = viewModel.scenarios.reduce((total, scenario) => total + scenario.openQuestions.length, 0)
  const emptyState = <div className="space-y-3 rounded-xl border border-dashed bg-card p-8 text-center"><Search aria-hidden="true" className="mx-auto size-6 text-primary" /><h3 className="font-medium">No matching scenarios</h3><p className="text-sm text-muted-foreground">Try another term or clear your search.</p><Button variant="outline" onClick={() => setQuery("")}>Clear search</Button></div>

  return (
    <div className="w-full">
      <section aria-label="Process header" className="border-b bg-linear-to-br from-primary/7 via-card to-background">
        <div className="mx-auto w-full max-w-[1600px] space-y-5 px-4 py-6 sm:px-8">
          <div className="flex flex-wrap items-center gap-2"><Badge variant="outline" className="gap-1.5 border-primary/15 bg-primary/5 text-primary"><Flag aria-hidden="true" className="size-3" />Code reviews</Badge><span className="text-xs text-muted-foreground">Process</span><span aria-hidden="true" className="size-1 rounded-full bg-border" /><span className="text-xs text-muted-foreground">Working draft</span></div>
          <div className="flex flex-col gap-4 xl:flex-row xl:items-center xl:justify-between">
            <div className="flex min-w-0 items-start gap-4">
              <span className="hidden size-12 shrink-0 items-center justify-center rounded-xl border border-primary/20 bg-primary/10 text-primary sm:flex"><Workflow aria-hidden="true" className="size-6" /></span>
              <div className="min-w-0 space-y-2"><h1 className="text-2xl font-semibold tracking-tight break-words sm:text-3xl">{title}</h1><p className="max-w-2xl text-sm leading-6 text-muted-foreground"><ConceptText>{viewModel.description}</ConceptText></p></div>
            </div>
            <Button asChild variant="outline" size="sm" className="w-fit shrink-0 bg-card/70"><a href={contextHref(viewModel.contextId)}><BookOpen aria-hidden="true" />View bounded context<ArrowRight aria-hidden="true" /></a></Button>
          </div>
          <div aria-label="Scenario overview" className="grid grid-cols-3 divide-x rounded-xl border bg-card/80 shadow-xs">
            <OverviewMetric icon={Layers} label="Scenarios" value={viewModel.scenarios.length} />
            <OverviewMetric icon={GitBranch} label="Alternative outcomes" value={alternativeCount} />
            <OverviewMetric icon={MessageCircleQuestion} label="Open questions" value={questionCount} />
          </div>
        </div>
      </section>
      <Tabs value={pageTab} onValueChange={changePageTab} className="mx-auto w-full max-w-[1600px] gap-6 px-4 pb-8 sm:px-8">
        <div ref={tabBarRef} className="sticky top-[calc(var(--app-header-height)+3.5rem)] z-10 flex flex-col gap-3 border-b bg-background pt-3 pb-3 sm:flex-row sm:items-center sm:justify-between">
          <TabsList aria-label="Process sections">
            <TabsTrigger value="scenarios"><Layers aria-hidden="true" />Scenarios<Badge variant="secondary" className="border border-primary/10 bg-primary/8 px-1.5 text-[10px] text-primary">{viewModel.scenarios.length}</Badge></TabsTrigger>
            <TabsTrigger value="progress"><Route aria-hidden="true" />Progress</TabsTrigger>
          </TabsList>
          {pageTab === "scenarios" && <div className="relative w-full sm:max-w-xs"><Search aria-hidden="true" className="absolute top-2.5 left-3 size-4 text-muted-foreground" /><Input type="search" aria-label="Search scenarios" placeholder="Search scenarios..." className="bg-card pl-9" value={query} onChange={(event) => setQuery(event.target.value)} /></div>}
        </div>
        <TabsContent value="scenarios" forceMount className="space-y-5 data-[state=inactive]:hidden">
          <section aria-labelledby="scenarios-heading" className="space-y-5">
            <h2 id="scenarios-heading" className="sr-only">Scenarios</h2>
            <div className="flex flex-wrap items-center justify-between gap-2 text-xs text-muted-foreground"><p>Business facts, decisions and outcomes.</p><p role="status">{query.trim() ? `${scenarios.length} of ${viewModel.scenarios.length}` : scenarios.length} {viewModel.scenarios.length === 1 ? "scenario" : "scenarios"}</p></div>
            <div ref={contentRef} className="min-w-0 space-y-10">
              {scenarios.map((scenario, index) => <ScenarioDetails key={scenario.id} scenario={scenario} number={index + 1} />)}
              {scenarios.length === 0 && emptyState}
            </div>
          </section>
        </TabsContent>
        <TabsContent value="progress" className="space-y-5">
          <div className="space-y-1"><h2 className="text-xl font-semibold tracking-tight">Reading progress</h2><p className="text-sm leading-6 text-muted-foreground">Your last reading position. Select a scenario to return to it.</p></div>
          {scenarios.length > 0 ? <ProgressPanel scenarios={scenarios} activeIndex={activeIndex} progress={progress} onSelect={selectScenario} /> : emptyState}
        </TabsContent>
        <aside aria-label="Scenario source" className="space-y-2 rounded-xl border bg-card p-4"><p className="flex items-center gap-2 text-xs font-medium"><BookOpen aria-hidden="true" className="size-3.5 shrink-0 text-primary" />{viewModel.source}</p><p className="text-xs leading-6 text-muted-foreground"><ConceptText>{viewModel.sourceNote}</ConceptText></p></aside>
      </Tabs>
    </div>
  )
}
