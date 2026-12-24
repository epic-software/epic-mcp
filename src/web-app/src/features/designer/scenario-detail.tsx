import { useState } from "react"
import type { EpicBridge as App } from "../../contracts/epic-module.ts"
import { Pencil } from "lucide-react"
import { Button } from "@epic/web-ui/components/button"
import { Tabs, TabsContent, TabsList, TabsTrigger, reviewTabClass, reviewTabListClass } from "@epic/web-ui/components/tabs"
import { callDesigner } from "./designer-gateway"
import { ScenarioSteps } from "./scenario-steps"
import { useOpenStepDraft } from "./step-draft"
import { ScenarioDiagram } from "./scenario-diagram"
import { ScenarioRequirements } from "./scenario-requirements"
import { ScenarioWorkItems, useScenarioWorkItems } from "./scenario-work-items"
import type { Scenario, ScenarioNarrative, ScenarioScope, WorkItemProviderRead } from "./scenario-model"

function FactList({ title, values }: { title: string; values: string[] }) {
  if (!values.length) return null
  return <section className="space-y-2">
    <h2 className="text-sm font-semibold">{title}</h2>
    <ul className="list-disc space-y-1 ps-4 text-sm text-muted-foreground">
      {values.map((value, index) => <li key={index}>{value}</li>)}
    </ul>
  </section>
}

export function ScenarioDetail({ app, scope, scenario, workItemProviders, onSaved, onEdit, onStepEditing }: {
  app: App
  scope: ScenarioScope
  scenario: Scenario
  workItemProviders: WorkItemProviderRead
  onSaved: (scenario: Scenario) => void
  onEdit: () => void
  onStepEditing: (editing: boolean) => void
}) {
  const { narrative } = scenario
  const [flowError, setFlowError] = useState("")
  const [creating, setCreating] = useState(false)
  const [openedWorkItems, setOpenedWorkItems] = useState(false)
  // A page that comes back with an open step editor opens the tabs that show it. Behind closed tabs the draft would stay out of sight.
  const stepsOpen = useOpenStepDraft(scope, scenario.processFlowId ?? undefined)
  const [tab, setTab] = useState(stepsOpen ? "process" : "overview")
  const workItems = useScenarioWorkItems(app, scope, scenario.id, workItemProviders, openedWorkItems)
  // A refresh can find that the workspace no longer has a provider. The open tab then gives way to the overview.
  const shownTab = tab === "work-items" && !workItems.available ? "overview" : tab

  async function createFlow() {
    if (creating) return
    setCreating(true)
    setFlowError("")
    try {
      onSaved(await callDesigner(app, "designer_scenario_save", { request: {
        ...scope, id: scenario.id, title: scenario.title, narrative, expectedVersion: scenario.version,
        newProcessFlowId: crypto.randomUUID(),
      } }))
    } catch (failure) {
      setFlowError(failure instanceof Error ? failure.message : "The process flow could not be created.")
    } finally {
      setCreating(false)
    }
  }

  return <article className="mx-auto w-full max-w-5xl space-y-6 px-5 py-6 sm:px-8 sm:py-8">
    <header className="grid grid-cols-[minmax(0,1fr)_auto] items-start gap-x-3 gap-y-2 border-b pb-5">
      <h1 className="min-w-0 text-2xl leading-[1.1] font-semibold tracking-[-0.045em] wrap-anywhere sm:text-3xl">{scenario.title}</h1>
      <Button type="button" size="sm" variant="outline" className="justify-self-end" onClick={onEdit} disabled={creating}>
        <Pencil aria-hidden /> Edit scenario
      </Button>
      <p className="col-span-2 max-w-3xl text-sm leading-6 wrap-anywhere whitespace-pre-wrap text-muted-foreground">{narrative.businessPurpose}</p>
    </header>

    <Tabs value={shownTab} onValueChange={next => { setTab(next); if (next === "work-items") setOpenedWorkItems(true) }}>
      <TabsList aria-label="Scenario views" className={reviewTabListClass}>
        <TabsTrigger value="overview" className={reviewTabClass}>Overview</TabsTrigger>
        <TabsTrigger value="process" className={reviewTabClass}>Process</TabsTrigger>
        <TabsTrigger value="requirements" className={reviewTabClass}>Requirements</TabsTrigger>
        {workItems.available && <TabsTrigger value="work-items" className={reviewTabClass}>Work items</TabsTrigger>}
      </TabsList>
      <TabsContent value="overview">
        <ScenarioOverview narrative={narrative} />
      </TabsContent>
      <TabsContent value="process" className="space-y-4">
        <h2 className="text-lg font-semibold">Process details &amp; visualization</h2>
        <Tabs defaultValue={stepsOpen ? "steps" : "visualization"}>
          <TabsList aria-label="Process views">
            <TabsTrigger value="visualization">Visualization</TabsTrigger>
            <TabsTrigger value="steps">Steps</TabsTrigger>
          </TabsList>
          <TabsContent value="visualization">
            {narrative.processDiagram
              ? <ScenarioDiagram source={narrative.processDiagram} />
              : <p className="text-sm text-muted-foreground">No visualization has been added.</p>}
          </TabsContent>
          <TabsContent value="steps">
            {scenario.processFlowId
              ? <ScenarioSteps key={scenario.processFlowId} app={app} scope={scope} flowId={scenario.processFlowId} onEditing={onStepEditing} />
              : <div className="space-y-3">
                <div className="flex flex-wrap items-center justify-between gap-2">
                  <h3 className="text-lg font-semibold">Process steps</h3>
                  <Button type="button" size="sm" variant="outline" disabled={creating} onClick={() => void createFlow()}>
                    {creating ? "Creating…" : "Create flow"}
                  </Button>
                </div>
                {flowError && <p role="alert" className="text-sm text-destructive">{flowError}</p>}
              </div>}
          </TabsContent>
        </Tabs>
      </TabsContent>
      <TabsContent value="requirements">
        <ScenarioRequirements app={app} scope={scope} scenarioId={scenario.id} />
      </TabsContent>
      {workItems.available && <TabsContent value="work-items">
        <ScenarioWorkItems app={app} workItems={workItems} />
      </TabsContent>}
    </Tabs>
  </article>
}

function ScenarioOverview({ narrative }: { narrative: ScenarioNarrative }) {
  return <div className="space-y-6">
    <dl className="grid gap-4 rounded-lg border bg-card p-4 text-sm sm:grid-cols-2">
      <div className="min-w-0 space-y-1"><dt className="font-semibold">Participant</dt><dd className="wrap-anywhere">{narrative.interaction.participant}</dd></div>
      <div className="min-w-0 space-y-1"><dt className="font-semibold">Trigger</dt><dd className="wrap-anywhere">{narrative.interaction.trigger}</dd></div>
    </dl>

    <FactList title="Scenario actions" values={narrative.interaction.actions} />

    <div className="grid gap-5 sm:grid-cols-2">
      <FactList title="Preconditions" values={narrative.startingFacts.preconditions} />
      <FactList title="Successful outcome" values={narrative.successfulOutcome} />
      <FactList title="Information used" values={narrative.interaction.informationUsed} />
      <FactList title="Assumptions" values={narrative.startingFacts.assumptions} />
    </div>

    {narrative.alternativeOutcomes.length > 0 && <section className="space-y-3 border-t pt-4">
      <h2 className="text-sm font-semibold">Alternative outcomes</h2>
      <dl className="grid gap-3 sm:grid-cols-2">
        {narrative.alternativeOutcomes.map((item, index) => <div className="rounded-lg border bg-card p-3 text-sm" key={index}>
          <dt className="font-medium">{item.title}</dt>
          <dd className="mt-1 text-muted-foreground">{item.outcome}{item.unresolved && <p className="mt-2">{item.unresolved}</p>}</dd>
        </div>)}
      </dl>
    </section>}
    {narrative.openQuestions.length > 0 && <FactList title="Open questions"
      values={narrative.openQuestions.map(item => `${item.question} ${item.blocks}`)} />}
    {narrative.sourceSections && <section className="space-y-1 border-t pt-4">
      <h2 className="text-sm font-semibold">Index source</h2>
      <p className="whitespace-pre-wrap text-sm text-muted-foreground">{narrative.sourceSections}</p>
    </section>}
  </div>
}
