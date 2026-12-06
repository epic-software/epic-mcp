import { useRef, useState, type ComponentProps, type ReactNode } from "react"
import { RefreshCw } from "lucide-react"
import { Button } from "@epic/web-ui/components/button"
import { Select, SelectContent, SelectItem, SelectTrigger, SelectValue } from "@epic/web-ui/components/select"
import { Page } from "@epic/web-ui/chrome/page"
import { DraftGuard } from "@epic/web-ui/chrome/leave-guard"
import type { EpicBridge as App, WorkspaceIdentity } from "@epic/web-ui/contracts"
import { navigate } from "@epic/web-ui/router"
import { callDesigner, DesignerRefreshContext, useDesignerData } from "./designer-gateway"
import type { ContextDefinition } from "./designer-payloads"
import { ScenarioNavigation } from "./scenario-navigation"
import { ScenarioEditor } from "./scenario-editor"
import { ScenarioDetail } from "./scenario-detail"
import { ScenarioDiagramProvider } from "./scenario-diagram"
import { scenarioSections, type Scenario, type ScenarioPlacement, type ScenarioScope, type ScenarioSection } from "./scenario-model"
import { designerContext, designerScenario } from "./routes"

type DesignerViewProps = {
  app: App
  workspace: WorkspaceIdentity
  contextId?: string
  scenarioId?: string
}
type DesignerControls = Pick<ComponentProps<typeof Page>, "actions" | "sidebarControl">

export function DesignerView(props: DesignerViewProps) {
  const [refresh, setRefresh] = useState(0)
  return <DesignerRefreshContext.Provider value={refresh}>
    <ScenarioDiagramProvider app={props.app}>
      <DesignerWorkspace {...props} onRefresh={() => setRefresh(revision => revision + 1)} />
    </ScenarioDiagramProvider>
  </DesignerRefreshContext.Provider>
}

function DesignerWorkspace({ app, workspace, contextId, scenarioId, onRefresh }: DesignerViewProps & { onRefresh: () => void }) {
  const [sidebarExpanded, setSidebarExpanded] = useState(true)
  const [result, , refreshError] = useDesignerData(app, "designer_domain_list", { workspaceId: workspace.id }, { retainOnUnavailable: true })
  const contexts = result?.data?.domains ?? []
  const active = contextId ? contexts.find(context => context.id === contextId) : contexts.length === 1 ? contexts[0] : undefined
  const layout: DesignerControls = {
    sidebarControl: { expanded: sidebarExpanded, onToggle: () => setSidebarExpanded(expanded => !expanded) },
    actions: <Button type="button" variant="ghost" size="icon-sm" aria-label="Refresh Designer" title="Refresh Designer" onClick={onRefresh}>
      <RefreshCw aria-hidden />
    </Button>,
  }
  const selector = (editing = false) => <aside aria-label="Context definitions" className="min-w-0 p-3">
    <Select value={active?.id ?? ""} onValueChange={contextId => navigate(designerContext, { contextId })} disabled={editing || contexts.length === 0}>
      <SelectTrigger aria-label="Context definition" className="w-full min-w-0 bg-background">
        <SelectValue placeholder="Select context definition" />
      </SelectTrigger>
      <SelectContent position="popper" align="start">
        {contexts.map(context => <SelectItem key={context.id} value={context.id}>{context.name}</SelectItem>)}
      </SelectContent>
    </Select>
  </aside>

  if (active) return <DesignerContext key={active.id} app={app} context={active} scenarioId={scenarioId}
    scope={{ workspaceId: workspace.id, domainId: active.id }} selector={selector} layout={layout} refreshError={refreshError} />

  const error = result?.error
  return <Page {...layout} title="Designer" sidebar={selector()}>
    <section aria-labelledby="designer-heading" className="p-5 sm:p-6">
      <h1 id="designer-heading" className="text-2xl font-semibold tracking-tight">Designer</h1>
      {error ? <p role="alert" className="mt-3 text-sm text-destructive">{error}</p>
        : !result ? <p role="status" className="mt-3 text-sm text-muted-foreground">Loading Designer…</p>
        : contextId ? <p role="alert" className="mt-3 text-sm text-destructive">The requested context definition is unavailable.</p>
        : contexts.length === 0 ? <p className="mt-3 text-sm text-muted-foreground">
          No context definitions in this workspace. Run <code>designer_domain_save</code> for this workspace in your MCP client,
          then refresh Designer to create a process.
        </p> : null}
    </section>
  </Page>
}

function DesignerContext({ app, context, scope, selector, layout, refreshError, scenarioId }: {
  app: App
  context: ContextDefinition
  scope: ScenarioScope
  selector: (editing?: boolean) => ReactNode
  layout: DesignerControls
  scenarioId?: string
  refreshError?: string
}) {
  const [result, setResult] = useDesignerData(app, "designer_scenario_list", scope)
  const scenarios = result?.data?.scenarios ?? []
  const [editor, setEditor] = useState<{ id: string; scenario?: Scenario; placement?: ScenarioPlacement }>()
  const [orderStatus, setOrderStatus] = useState<{ kind: "saving" | "saved" } | { kind: "error"; message: string }>()
  const orderInFlight = useRef(false)
  const sections = scenarioSections(scenarios)
  const scenario = scenarioId ? scenarios.find(item => item.id === scenarioId) : sections[0]?.scenarios[0]

  function selectScenario(id: string) {
    navigate(designerScenario, { contextId: context.id, scenarioId: id })
  }

  function create(section: ScenarioSection) {
    const position = Math.max(-1, ...section.scenarios.map(item => item.narrative.placement?.position ?? 0)) + 1
    setEditor({ id: crypto.randomUUID(), placement: { section: section.title, sectionOrder: section.order, position } })
  }

  function updateScenarios(updated: Scenario[]) {
    setResult(current => {
      const merged = new Map(current?.data?.scenarios.map(item => [item.id, item]))
      for (const item of updated) {
        if ((merged.get(item.id)?.version ?? -1) <= item.version) merged.set(item.id, item)
      }
      return { data: { scenarios: [...merged.values()] } }
    })
  }

  function updateScenario(updated: Scenario) {
    updateScenarios([updated])
  }

  async function reorder(section: ScenarioSection, ordered: Scenario[]) {
    if (orderInFlight.current || editor) return
    orderInFlight.current = true
    setOrderStatus({ kind: "saving" })
    try {
      const request = { ...scope, section: section.title, order: ordered.map(item => ({ id: item.id, expectedVersion: item.version })) }
      const saved = await callDesigner(app, "designer_scenario_reorder", { request })
      updateScenarios(saved.scenarios)
      setOrderStatus({ kind: "saved" })
    } catch (failure) {
      let message = failure instanceof Error ? failure.message : "Scenario order could not be saved."
      try {
        const refreshed = await callDesigner(app, "designer_scenario_list", scope)
        updateScenarios(refreshed.scenarios)
      } catch {
        message += " Reload Designer before trying again."
      }
      setOrderStatus({ kind: "error", message })
    } finally {
      orderInFlight.current = false
    }
  }

  function saved(updated: Scenario) {
    updateScenario(updated)
    selectScenario(updated.id)
    setEditor(undefined)
  }

  return <Page {...layout} title={scenario?.title ?? context.name} sidebar={<>{selector(Boolean(editor))}
      {result?.data && <ScenarioNavigation sections={sections} selected={scenario?.id}
        onSelect={selectScenario} onCreate={create} onOrder={(section, ordered) => void reorder(section, ordered)}
        editing={Boolean(editor)} savingOrder={orderStatus?.kind === "saving"} savedOrder={orderStatus?.kind === "saved"}
        orderError={orderStatus?.kind === "error" ? orderStatus.message : undefined} />}
    </>} crumbs={[{ title: context.name }, ...(scenario ? [{ title: scenario.title }] : [])]}>
    {refreshError && <p role="alert" className="px-5 pt-4 text-sm text-destructive">{refreshError}</p>}
    {scenario ? <ScenarioDetail key={scenario.id} app={app} scope={scope} scenario={scenario} onSaved={updateScenario}
      onEdit={() => setEditor({ id: scenario.id, scenario })} />
      : <section className="p-5 sm:p-6">
          <h1 className="text-2xl font-semibold tracking-tight">{context.name}</h1>
          {result?.error ? <p role="alert" className="mt-3 text-sm text-destructive">{result.error}</p>
            : !result ? <p role="status" className="mt-3 text-sm text-muted-foreground">Loading scenarios…</p>
            : scenarioId ? <p role="alert" className="mt-3 text-sm text-destructive">The requested scenario is unavailable.</p>
            : <p className="mt-3 max-w-prose whitespace-pre-wrap text-sm text-muted-foreground">{context.purpose}</p>}
        </section>}
    <DraftGuard label="Designer" dirty={Boolean(editor)} />
    {editor && <ScenarioEditor key={`editor-${editor.id}`} app={app} scope={scope} draft={editor} onClose={() => setEditor(undefined)} onSaved={saved} />}
  </Page>
}
