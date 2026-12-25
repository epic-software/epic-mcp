import { useState } from "react"
import { Pencil } from "lucide-react"
import { DraftGuard } from "@epic/web-ui/chrome/leave-guard"
import { Button } from "@epic/web-ui/components/button"
import { Tabs, TabsContent, TabsList, TabsTrigger, reviewTabClass, reviewTabListClass } from "@epic/web-ui/components/tabs"
import { errorMessage } from "../errors.ts"
import { useWrites } from "../host.tsx"
import { createWriteAttempt } from "../write.ts"
import type { DesignerGateway } from "./gateway.ts"
import { SaveNotes } from "./save-notes.tsx"
import { ScenarioSteps } from "./scenario-steps.tsx"
import { useOpenStepDraft } from "./step-draft.ts"
import { ScenarioDiagram } from "./scenario-diagram.tsx"
import { ScenarioRequirements } from "./scenario-requirements.tsx"
import { ScenarioWorkItems, useScenarioWorkItems } from "./scenario-work-items.tsx"
import type { Scenario, ScenarioNarrative, ScenarioScope, WorkItemProviderRead } from "./scenario-model.ts"

function FactList({ title, values }: { title: string; values: string[] }) {
  if (!values.length) return null
  return <section className="space-y-2">
    <h2 className="text-sm font-semibold tracking-tight">{title}</h2>
    <ul className="list-disc space-y-1 ps-4 text-sm text-muted-foreground">
      {values.map((value, index) => <li key={index}>{value}</li>)}
    </ul>
  </section>
}

export function ScenarioDetail({ gateway, scope, scenario, workItemProviders, onSaved, onEdit, onStepEditing }: {
  gateway: DesignerGateway
  scope: ScenarioScope
  scenario: Scenario
  workItemProviders: WorkItemProviderRead
  onSaved: (scenario: Scenario) => void
  onEdit: () => void
  onStepEditing: (editing: boolean) => void
}) {
  const { narrative } = scenario
  const may = useWrites("designer")
  const [flowError, setFlowError] = useState("")
  const [creating, setCreating] = useState(false)
  // A repeat names the same flow, so a flow whose creation ended unknown is never created twice.
  const [newProcessFlowId] = useState(() => crypto.randomUUID())
  const [attempt] = useState(createWriteAttempt)
  const uncertain = Boolean(gateway.idempotentWrites && !creating && attempt.uncertain)
  const [openedWorkItems, setOpenedWorkItems] = useState(false)
  // A page that comes back with an open step editor opens the tabs that show it. Behind closed tabs the draft would stay out of sight.
  const stepsOpen = useOpenStepDraft(scope, scenario.processFlowId ?? undefined)
  const [tab, setTab] = useState(stepsOpen ? "process" : "overview")
  const workItems = useScenarioWorkItems(gateway, scope, scenario.id, workItemProviders, openedWorkItems)
  // A refresh can find neither a provider in the workspace nor a link. The open tab then gives way to the overview.
  const shownTab = tab === "work-items" && !workItems.shown ? "overview" : tab

  async function createFlow() {
    if (creating) return
    setCreating(true)
    setFlowError("")
    try {
      onSaved(await attempt.send({
        ...scope, id: scenario.id, title: scenario.title, narrative, expectedVersion: scenario.version, newProcessFlowId,
      }, request => gateway.saveScenario(request)))
    } catch (failure) {
      setFlowError(errorMessage(failure, "The process flow could not be created."))
    } finally {
      setCreating(false)
    }
  }

  return <article className="mx-auto w-full max-w-5xl space-y-6 px-5 py-6 sm:px-8 sm:py-8">
    {/* These saves have no open form, so the scenario itself reports the one that is on its way. */}
    <DraftGuard label="Designer" dirty={creating || workItems.saving} />
    <header className="grid grid-cols-[minmax(0,1fr)_auto] items-start gap-x-3 gap-y-2 border-b pb-5">
      <h1 className="min-w-0 text-2xl leading-[1.1] font-semibold tracking-[-0.045em] wrap-anywhere sm:text-3xl">{scenario.title}</h1>
      {may("saveScenario") && <Button type="button" size="sm" variant="outline" className="justify-self-end" onClick={onEdit} disabled={creating}>
        <Pencil aria-hidden /> Edit scenario
      </Button>}
      <p className="col-span-2 max-w-3xl text-sm leading-6 wrap-anywhere whitespace-pre-wrap text-muted-foreground">{narrative.businessPurpose}</p>
    </header>

    <Tabs value={shownTab} onValueChange={next => { setTab(next); if (next === "work-items") setOpenedWorkItems(true) }}>
      <TabsList aria-label="Scenario views" className={reviewTabListClass}>
        <TabsTrigger value="overview" className={reviewTabClass}>Overview</TabsTrigger>
        <TabsTrigger value="process" className={reviewTabClass}>Process</TabsTrigger>
        <TabsTrigger value="requirements" className={reviewTabClass}>Requirements</TabsTrigger>
        {workItems.shown && <TabsTrigger value="work-items" className={reviewTabClass}>Work items</TabsTrigger>}
      </TabsList>
      <TabsContent value="overview">
        <ScenarioOverview narrative={narrative} />
      </TabsContent>
      <TabsContent value="process" className="space-y-4">
        <h2 className="text-lg font-semibold tracking-tight">Process details &amp; visualization</h2>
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
              ? <ScenarioSteps key={scenario.processFlowId} gateway={gateway} scope={scope} flowId={scenario.processFlowId} onEditing={onStepEditing} />
              : <div className="space-y-3">
                <div className="flex flex-wrap items-center justify-between gap-2">
                  <h3 className="text-lg font-semibold tracking-[-0.018em]">Process steps</h3>
                  {may("createFlow") && <Button type="button" size="sm" variant="outline" disabled={creating} onClick={() => void createFlow()}>
                    {creating ? "Creating…" : uncertain ? "Retry same request" : "Create flow"}
                  </Button>}
                </div>
                {!may("createFlow") && <p className="text-sm text-muted-foreground">This scenario has no process flow.</p>}
                {flowError && <p role="alert" className="text-sm text-destructive">{flowError}</p>}
                <SaveNotes allowed uncertain={uncertain} />
              </div>}
          </TabsContent>
        </Tabs>
      </TabsContent>
      <TabsContent value="requirements">
        <ScenarioRequirements gateway={gateway} scope={scope} scenarioId={scenario.id} />
      </TabsContent>
      {workItems.shown && <TabsContent value="work-items">
        <ScenarioWorkItems workItems={workItems} />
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
      <h2 className="text-sm font-semibold tracking-tight">Alternative outcomes</h2>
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
      <h2 className="text-sm font-semibold tracking-tight">Index source</h2>
      <p className="whitespace-pre-wrap text-sm text-muted-foreground">{narrative.sourceSections}</p>
    </section>}
  </div>
}
