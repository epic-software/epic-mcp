import { useEffect, useRef, useState, type ComponentProps, type ReactNode } from "react"
import { applyHostStyleVariables, type App, type McpUiHostContext } from "@modelcontextprotocol/ext-apps"
import { RefreshCw } from "lucide-react"
import { Button } from "@epic/web-ui/components/button"
import { AppLayout } from "@epic/web-ui/components/app-layout"
import { Select, SelectContent, SelectItem, SelectTrigger, SelectValue } from "@epic/web-ui/components/select"
import { ThemeProvider } from "@epic/web-ui/components/theme-provider"
import { ThemeSwitch } from "@epic/web-ui/components/theme-switch"

import { callDesigner, DesignerRefreshContext, useDesignerData } from "./designer-gateway"
import { ScenarioNavigation } from "./scenario-navigation"
import { ScenarioEditor } from "./scenario-editor"
import { ScenarioDetail } from "./scenario-detail"
import { ScenarioDiagramProvider } from "./scenario-diagram"
import { scenarioSections, type Scenario, type ScenarioPlacement, type ScenarioScope, type ScenarioSection } from "./scenario-model"

type Workspace = { id: string; name: string }
type ContextDefinition = { id: string; name: string; purpose: string }
type DesignerViewProps = { app: App; moduleControl?: ReactNode; workspaceId?: string }
type DesignerControls = Pick<ComponentProps<typeof AppLayout>, "moduleControl" | "actions" | "sidebarControl">

export function DesignerView(props: DesignerViewProps) {
  const [refresh, setRefresh] = useState(0)
  return <DesignerRefreshContext.Provider value={refresh}>
    <ScenarioDiagramProvider app={props.app}>
      <DesignerCatalog {...props} onRefresh={() => setRefresh(revision => revision + 1)} />
    </ScenarioDiagramProvider>
  </DesignerRefreshContext.Provider>
}

function DesignerCatalog({ app, moduleControl, workspaceId, onRefresh }: DesignerViewProps & { onRefresh: () => void }) {
  const [hostTheme, setHostTheme] = useState(() => app.getHostContext()?.theme)
  const [selectedWorkspaceId, setSelectedWorkspaceId] = useState(workspaceId)
  const [sidebarExpanded, setSidebarExpanded] = useState(true)
  const [catalog, , refreshError] = useDesignerData<{ workspaces: Workspace[] }>(app, "designer_workspace_list", {}, { retainOnUnavailable: true })
  const workspaces = catalog?.data?.workspaces ?? []
  const workspace = selectedWorkspaceId === undefined ? workspaces[0] : workspaces.find(item => item.id === selectedWorkspaceId)
  const workspaceUnavailable = Boolean(catalog?.data && selectedWorkspaceId !== undefined && !workspace)

  useEffect(() => {
    function applyContext(context?: McpUiHostContext) {
      if (context?.theme) setHostTheme(context.theme)
      if (context?.styles?.variables) applyHostStyleVariables(context.styles.variables)
    }

    applyContext(app.getHostContext())
    app.addEventListener("hostcontextchanged", applyContext)
    return () => app.removeEventListener("hostcontextchanged", applyContext)
  }, [app])

  return <ThemeProvider hostTheme={hostTheme}>
    <DesignerWorkspace key={workspace?.id} app={app}
      controls={{
        moduleControl,
        sidebarControl: { expanded: sidebarExpanded, onToggle: () => setSidebarExpanded(expanded => !expanded) },
        actions: <>
          <Button type="button" variant="ghost" size="icon-sm" aria-label="Refresh Designer" title="Refresh Designer" onClick={onRefresh}>
            <RefreshCw aria-hidden />
          </Button>
          <ThemeSwitch />
        </>,
      }}
      workspace={workspace} workspaces={workspaces} onSelectWorkspace={setSelectedWorkspaceId}
      workspaceUnavailable={workspaceUnavailable} catalogLoading={!catalog} catalogError={refreshError ?? catalog?.error} />
  </ThemeProvider>
}

function DesignerWorkspace({ app, controls, workspace, workspaces, onSelectWorkspace, workspaceUnavailable, catalogLoading, catalogError }: {
  app: App
  controls: DesignerControls
  workspace?: Workspace
  workspaces: Workspace[]
  onSelectWorkspace: (workspaceId: string) => void
  workspaceUnavailable: boolean
  catalogLoading: boolean
  catalogError?: string
}) {
  const [result] = useDesignerData<{ domains: ContextDefinition[] }>(app, "designer_domain_list", { workspaceId: workspace?.id }, { enabled: Boolean(workspace) })
  const contexts = result?.data?.domains ?? []
  const [selectedId, setSelectedId] = useState("")
  const active = contexts.find(context => context.id === selectedId) ?? (contexts.length === 1 ? contexts[0] : undefined)
  const error = catalogError ?? result?.error
  const loading = catalogLoading || Boolean(workspace && !result)
  const selector = <aside aria-label="Context definitions" className="min-w-0 p-3">
    <Select value={active?.id ?? ""} onValueChange={setSelectedId} disabled={contexts.length === 0}>
      <SelectTrigger aria-label="Context definition" className="w-full min-w-0 bg-background">
        <SelectValue placeholder="Select context definition" />
      </SelectTrigger>
      <SelectContent position="popper" align="start">
        {contexts.map(context => <SelectItem key={context.id} value={context.id}>{context.name}</SelectItem>)}
      </SelectContent>
    </Select>
  </aside>

  const layout = {
    module: "designer",
    ...controls,
    workspaceNavigation: workspaces.length ? { current: workspace, workspaces, onSelect: onSelectWorkspace } : undefined,
  }

  if (workspace && active) {
    return <DesignerContext key={active.id} app={app} context={active}
      scope={{ workspaceId: workspace.id, domainId: active.id }} selector={selector} layout={layout} refreshError={catalogError} />
  }

  return <AppLayout {...layout} sidebar={selector} crumbs={[{ title: "Designer" }]}>
    <section aria-labelledby="designer-heading" className="p-5 sm:p-6">
      <h1 id="designer-heading" className="text-2xl font-semibold tracking-tight">Designer</h1>
      {error ? <p role="alert" className="mt-3 text-sm text-destructive">{error}</p>
        : loading ? <p role="status" className="mt-3 text-sm text-muted-foreground">Loading Designer…</p>
        : workspaceUnavailable ? <p role="alert" className="mt-3 text-sm text-destructive">The requested workspace is unavailable.</p>
        : !workspace ? <p className="mt-3 text-sm text-muted-foreground">
          No Epic workspaces are available. Create one in Workspace using the same database, then refresh Designer.
          For a Designer-only launch, open Workspace with <code>./epic.ps1 workspace -Database &lt;absolute-path&gt;</code>.
        </p>
        : contexts.length === 0 ? <p className="mt-3 text-sm text-muted-foreground">
          No context definitions in this workspace. Run <code>designer_domain_save</code> for this workspace in your MCP client,
          then refresh Designer to create a process.
        </p>
        : null}
    </section>
  </AppLayout>
}

function DesignerContext({ app, context, scope, selector, layout, refreshError }: {
  app: App
  context: ContextDefinition
  scope: ScenarioScope
  selector: ReactNode
  layout: DesignerControls & Pick<ComponentProps<typeof AppLayout>, "module" | "workspaceNavigation">
  refreshError?: string
}) {
  const [result, setResult] = useDesignerData<{ scenarios: Scenario[] }>(app, "designer_scenario_list", scope)
  const scenarios = result?.data?.scenarios ?? []
  const [selectedId, setSelectedId] = useState<string>()
  const [editor, setEditor] = useState<{ id: string; scenario?: Scenario; placement?: ScenarioPlacement }>()
  const [orderStatus, setOrderStatus] = useState<{ kind: "saving" | "saved" } | { kind: "error"; message: string }>()
  const orderInFlight = useRef(false)
  const sections = scenarioSections(scenarios)
  const scenario = scenarios.find(item => item.id === selectedId) ?? sections[0]?.scenarios[0]
  const activeScenarioId = scenario?.id

  useEffect(() => {
    if (activeScenarioId) setSelectedId(activeScenarioId)
  }, [activeScenarioId])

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
    setSelectedId(current => current ?? scenario?.id)
    setOrderStatus({ kind: "saving" })
    try {
      const request = { ...scope, section: section.title, order: ordered.map(item => ({ id: item.id, expectedVersion: item.version })) }
      const saved = await callDesigner<{ scenarios: Scenario[] }>(app, "designer_scenario_reorder", { request })
      updateScenarios(saved.scenarios)
      setOrderStatus({ kind: "saved" })
    } catch (failure) {
      let message = failure instanceof Error ? failure.message : "Scenario order could not be saved."
      try {
        const refreshed = await callDesigner<{ scenarios: Scenario[] }>(app, "designer_scenario_list", scope)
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
    setSelectedId(updated.id)
    setEditor(undefined)
  }

  return <AppLayout {...layout} sidebar={<>{selector}
      {result?.data && <ScenarioNavigation sections={sections} selected={scenario?.id}
        onSelect={setSelectedId} onCreate={create} onOrder={(section, ordered) => void reorder(section, ordered)}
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
            : <p className="mt-3 max-w-prose whitespace-pre-wrap text-sm text-muted-foreground">{context.purpose}</p>}
        </section>}
    {editor && <ScenarioEditor key={`editor-${editor.id}`} app={app} scope={scope} draft={editor} onClose={() => setEditor(undefined)} onSaved={saved} />}
  </AppLayout>
}
