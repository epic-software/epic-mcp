import { useCallback, useEffect, useRef, useState, type ReactNode } from "react"
import { RefreshCw } from "lucide-react"
import { Button } from "@epic/web-ui/components/button"
import { Select, SelectContent, SelectItem, SelectTrigger, SelectValue } from "@epic/web-ui/components/select"
import { Page } from "@epic/web-ui/chrome/page"
import { DraftGuard, usePageHome } from "@epic/web-ui/chrome/leave-guard"
import { useDeferredPage } from "@epic/web-ui/deferred-page"
import type { Scope } from "@epic/web-ui/scope"
import { errorMessage } from "../errors.ts"
import { useWrites } from "../host.tsx"
import { createWriteAttempt, type WriteAttempt } from "../write.ts"
import { useAbsence } from "./absence.ts"
import { DesignerRefreshContext, useDesignerData } from "./designer-read.ts"
import type { DesignerGateway } from "./gateway.ts"
import type { ContextDefinition } from "./payloads.ts"
import { ScenarioNavigation } from "./scenario-navigation.tsx"
import { ScenarioEditor } from "./scenario-editor.tsx"
import { ScenarioDetail } from "./scenario-detail.tsx"
import { scenarioSections, type Scenario, type ScenarioPlacement, type ScenarioScope, type ScenarioSection } from "./scenario-model.ts"
import { DesignerScope } from "./step-draft.ts"

/** Where the reader is. It is plain data, so a shell can keep it in memory or in an address. The IDs are free text. */
export interface DesignerLocation {
  workspaceId: string
  /** The open context definition. Without it a workspace with a single context opens that one, and any other asks for a choice. */
  domainId?: string
  /** The open scenario. Without it the context opens with its first scenario. */
  scenarioId?: string
}

export type DesignerDomainLocation = Required<Pick<DesignerLocation, "workspaceId" | "domainId">>
export type DesignerScenarioLocation = Required<DesignerLocation>

/** What the view asks of the shell. The shell answers by passing another location. */
export interface DesignerNavigation {
  /** The person chose another context definition. */
  openDomain(to: DesignerDomainLocation): void
  /** The person chose a scenario. */
  openScenario(to: DesignerScenarioLocation): void
  /**
   * The view names the scenario that it shows now: the one that was just saved, or the first one before a new order can replace
   * it. The person did not leave a page, so a shell with a history replaces the current entry and asks about no draft.
   */
  showScenario(to: DesignerScenarioLocation): void
}

export interface DesignerProps {
  gateway: DesignerGateway
  location: DesignerLocation
  navigation: DesignerNavigation
  /** The scope of this workspace. The drafts that outlive a Designer page are held there. The shell ends it with the workspace. */
  workspaceScope: Scope
  /** What a person can do about a workspace without context definitions, in the words of the shell. */
  emptyGuidance?: ReactNode
}
type ScenarioDraft = { id: string; scenario?: Scenario; placement?: ScenarioPlacement }

export function Designer(props: DesignerProps) {
  const [refresh, setRefresh] = useState(0)
  return <DesignerScope.Provider value={props.workspaceScope}><DesignerRefreshContext.Provider value={refresh}>
    <DesignerWorkspace {...props} onRefresh={() => setRefresh(revision => revision + 1)} />
  </DesignerRefreshContext.Provider></DesignerScope.Provider>
}

function DesignerWorkspace({ gateway, location, navigation, emptyGuidance, onRefresh }: DesignerProps & { onRefresh: () => void }) {
  const { workspaceId, domainId: contextId, scenarioId } = location
  const [editingContextId, setEditingContextId] = useState<string>()
  const [result, , refreshError] = useDesignerData(["domains", { workspaceId }],
    signal => gateway.domains({ workspaceId }, { signal }), { retainOnUnavailable: true })
  const contexts = result?.data?.domains ?? []
  const routedId = contextId ?? (contexts.length === 1 ? contexts[0].id : undefined)
  const editing = editingContextId !== undefined && contexts.some(context => context.id === editingContextId)
  if (editingContextId && !editing) setEditingContextId(undefined)
  const { value: shown } = useDeferredPage(JSON.stringify([routedId, scenarioId]), { contextId: routedId, scenarioId }, { hold: editing })
  const active = contexts.find(context => context.id === (editing ? shown.contextId : routedId))
  const activeId = active?.id
  const onEditing = useCallback((open: boolean) => setEditingContextId(open ? activeId : undefined), [activeId])
  usePageHome(editing ? () => setEditingContextId(undefined) : undefined)
  const actions = <Button type="button" variant="ghost" size="icon-sm" aria-label="Refresh Designer" title="Refresh Designer" onClick={onRefresh}>
    <RefreshCw aria-hidden />
  </Button>
  const selector = (editing = false) => <aside aria-label="Context definitions" className="min-w-0 p-3">
    <Select value={active?.id ?? ""} onValueChange={domainId => navigation.openDomain({ workspaceId, domainId })} disabled={editing || contexts.length === 0}>
      <SelectTrigger aria-label="Context definition" className="w-full min-w-0 bg-background">
        <SelectValue placeholder="Select context definition" />
      </SelectTrigger>
      <SelectContent position="popper" align="start">
        {contexts.map(context => <SelectItem key={context.id} value={context.id}>{context.name}</SelectItem>)}
      </SelectContent>
    </Select>
  </aside>

  if (active) return <><DraftGuard label="Designer" dirty={editing} /><DesignerContext key={active.id} gateway={gateway} navigation={navigation} context={active} scenarioId={editing ? shown.scenarioId : scenarioId}
    scope={{ workspaceId, domainId: active.id }} selector={selector} actions={actions} refreshError={refreshError}
    onEditing={onEditing} /></>

  const error = result?.error
  return <Page actions={actions} title="Designer" sidebar={selector()}>
    <section aria-labelledby="designer-heading" className="p-5 sm:p-6">
      <h1 id="designer-heading" className="text-2xl leading-[1.1] font-semibold tracking-[-0.045em]">Designer</h1>
      {refreshError && <p role="alert" className="mt-3 text-sm text-destructive">{refreshError}</p>}
      {error ? <p role="alert" className="mt-3 text-sm text-destructive">{error}</p>
        : !result ? <p role="status" className="mt-3 text-sm text-muted-foreground">Loading Designer…</p>
        : contextId ? <p role="alert" className="mt-3 text-sm text-destructive">The requested context definition is unavailable.</p>
        : contexts.length === 0 ? <p className="mt-3 text-sm text-muted-foreground">
          No context definitions in this workspace.{emptyGuidance && <> {emptyGuidance}</>}
        </p> : null}
    </section>
  </Page>
}

function DesignerContext({ gateway, navigation, context, scope, selector, actions, refreshError, scenarioId, onEditing }: {
  gateway: DesignerGateway
  navigation: DesignerNavigation
  context: ContextDefinition
  scope: ScenarioScope
  selector: (editing?: boolean) => ReactNode
  actions: ReactNode
  scenarioId?: string
  refreshError?: string
  onEditing: (editing: boolean) => void
}) {
  const [result, setResult] = useDesignerData(["scenarios", scope], signal => gateway.scenarios(scope, { signal }))
  // The work-item providers of the workspace decide whether a scenario shows work items. They are read
  // once here and not for every scenario, so the tabs stay the same from one scenario to the next.
  const workItems = useAbsence(gateway).workItems ? undefined : gateway.workItems
  const [workItemProviders] = useDesignerData(["workItemProviders", { workspaceId: scope.workspaceId }],
    signal => workItems!.providers({ workspaceId: scope.workspaceId }, { signal }), { enabled: workItems !== undefined })
  const scenarios = result?.data?.scenarios ?? []
  const [editor, setEditor] = useState<ScenarioDraft>()
  const editing = Boolean(editor)
  // A save can navigate only while this Designer view is visible.
  const visibleNow = useRef(false)
  useEffect(() => {
    visibleNow.current = true
    return () => { visibleNow.current = false }
  }, [])
  const [orderStatus, setOrderStatus] = useState<{ kind: "saving" | "saved" } | { kind: "error"; message: string }>()
  const orderInFlight = useRef(false)
  const orderAttempts = useRef(new Map<string, WriteAttempt>())
  const mayReorder = useWrites("designer")("reorderScenarios")
  const sections = scenarioSections(scenarios)
  const scenario = scenarioId ? scenarios.find(item => item.id === scenarioId) : sections[0]?.scenarios[0]

  function selectScenario(id: string) {
    navigation.openScenario({ ...scope, scenarioId: id })
  }

  function showScenario(id: string) {
    navigation.showScenario({ ...scope, scenarioId: id })
  }

  function edit(draft: ScenarioDraft | undefined) {
    setEditor(draft)
    onEditing(draft !== undefined)
  }

  function create(section: ScenarioSection) {
    const position = Math.max(-1, ...section.scenarios.map(item => item.narrative.placement?.position ?? 0)) + 1
    edit({ id: crypto.randomUUID(), placement: { section: section.title, sectionOrder: section.order, position } })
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
    if (orderInFlight.current || editor || !mayReorder) return
    // Without a scenario in the route, the first scenario is shown, and the new order could replace it.
    if (!scenarioId && scenario) showScenario(scenario.id)
    orderInFlight.current = true
    setOrderStatus({ kind: "saving" })
    const attempt = orderAttempts.current.get(section.title) ?? createWriteAttempt()
    orderAttempts.current.set(section.title, attempt)
    try {
      const request = { ...scope, section: section.title, order: ordered.map(item => ({ id: item.id, expectedVersion: item.version })) }
      const saved = await attempt.send(request, sent => gateway.reorderScenarios(sent))
      updateScenarios(saved.scenarios)
      setOrderStatus({ kind: "saved" })
    } catch (failure) {
      let message = errorMessage(failure, "Scenario order could not be saved.")
      try {
        const refreshed = await gateway.scenarios(scope)
        updateScenarios(refreshed.scenarios)
        // The order that the server holds is on screen, whether or not it is the one that was sent.
        attempt.settle()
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
    edit(undefined)
    // A save can finish after the user left this context. It then only updates the list.
    if (visibleNow.current) showScenario(updated.id)
  }

  // The editor stays non-modal for the shell's module and workspace controls. The Designer page behind it is inert.
  return <Page actions={actions} pageControlsInert={editing} title={scenario?.title ?? context.name} sidebar={<div inert={editing}>{selector(editing)}
      {result?.data && <ScenarioNavigation sections={sections} selected={scenario?.id}
        onSelect={selectScenario} onCreate={create} onOrder={(section, ordered) => void reorder(section, ordered)}
        editing={editing} savingOrder={orderStatus?.kind === "saving"} savedOrder={orderStatus?.kind === "saved"}
        orderError={orderStatus?.kind === "error" ? orderStatus.message : undefined} />}
    </div>} crumbs={[{ title: context.name }, ...(scenario ? [{ title: scenario.title }] : [])]}>
    <div inert={editing}>
      {refreshError && <p role="alert" className="px-5 pt-4 text-sm text-destructive">{refreshError}</p>}
      {scenario ? <ScenarioDetail key={scenario.id} gateway={gateway} scope={scope} scenario={scenario} workItemProviders={workItemProviders}
        onSaved={updateScenario} onEdit={() => edit({ id: scenario.id, scenario })} onStepEditing={onEditing} />
        : <section className="p-5 sm:p-6">
            <h1 className="text-2xl leading-[1.1] font-semibold tracking-[-0.045em]">{context.name}</h1>
            {result?.error ? <p role="alert" className="mt-3 text-sm text-destructive">{result.error}</p>
              : !result ? <p role="status" className="mt-3 text-sm text-muted-foreground">Loading scenarios…</p>
              : scenarioId ? <p role="alert" className="mt-3 text-sm text-destructive">The requested scenario is unavailable.</p>
              : <p className="mt-3 max-w-prose whitespace-pre-wrap text-sm text-muted-foreground">{context.purpose}</p>}
          </section>}
    </div>

    {editor && <ScenarioEditor key={`editor-${editor.id}`} gateway={gateway} scope={scope} draft={editor} onClose={() => edit(undefined)} onSaved={saved} />}
  </Page>
}
