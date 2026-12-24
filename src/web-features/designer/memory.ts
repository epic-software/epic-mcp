import { GatewayError } from "../errors.ts"
import { createMemory, type GatewayMemory } from "../memory.ts"
import { designerFixtures, designerRecordedFixtures, designerWithheldImplementation } from "./fixtures.ts"
import type { DesignerGateway, SaveFlowRequest, SaveScenarioRequest } from "./gateway.ts"
import { designerParsers, type DesignerOperation, type FlowResult } from "./payloads.ts"
import type { Scenario, ScenarioScope } from "./scenario-model.ts"

export interface DesignerMemory extends DesignerGateway, GatewayMemory<DesignerOperation> {}

export interface DesignerMemoryOptions extends Pick<DesignerGateway, "idempotentWrites"> {
  /** Without it the gateway has no implementation evidence. */
  implementation?: boolean
  /** Without it the gateway has no work items. */
  workItems?: boolean
  /** Without it the gateway reaches no work-item provider: it has recorded links and removes them, and makes none. */
  providers?: boolean
  /** With it the evidence and the links are those that a host recorded. */
  recorded?: boolean
  /** With it the reader does not get the source texts of the recorded evidence. */
  withheld?: boolean
}

/**
 * A Designer that lives in memory, for component tests. It starts with the context of the fixtures and applies edits to it.
 * It keeps the versions as the server does, and refuses an edit of another version. The trace stays that of the fixture.
 * With `idempotentWrites` it keeps the operation ID of a write and answers a repeat with the first receipt.
 */
export function createDesignerMemory({ idempotentWrites = false, implementation = true, workItems = true, providers: reachesProviders = true,
  recorded = false, withheld = false }: DesignerMemoryOptions = {}): DesignerMemory {
  const seed = structuredClone({ ...designerFixtures, ...recorded && designerRecordedFixtures, ...withheld && { implementation: designerWithheldImplementation } })
  const workspaces = designerParsers.workspaces(seed.workspaces, "")
  const domains = designerParsers.domains(seed.domains, "")
  const { scenarios } = designerParsers.scenarios(seed.scenarios, "")
  const flow = designerParsers.flow(seed.flow, "")
  const flows = new Map([[flow.flow.id, flow]])
  const { references } = designerParsers.workItems(seed.workItems, "")
  const providers = designerParsers.workItemProviders(seed.workItemProviders, "")
  const [workspace] = workspaces.workspaces
  const [domain] = domains.domains
  const links = new Map([[designerParsers.saveScenario(seed.saveScenario, "").id, references]])
  const { memory, run, once } = createMemory<DesignerOperation>()

  function conflict(message: string): never {
    throw new GatewayError("write-rejected", message, { writeOutcome: "Rejected" })
  }

  function scoped<T>(scope: ScenarioScope, value: T) {
    if (scope.workspaceId !== workspace.id || scope.domainId !== domain.id)
      throw new GatewayError("rejected", "The requested workspace or context is unavailable.")
    return value
  }

  function write<T>(operation: DesignerOperation, request: { operationId: string }, signal: AbortSignal | undefined, save: () => T) {
    return run(operation, request, signal, () => idempotentWrites ? once(request.operationId, request, save) : save())
  }

  function saveScenario({ id, title, narrative, expectedVersion, newProcessFlowId }: SaveScenarioRequest): Scenario {
    const index = scenarios.findIndex(scenario => scenario.id === id)
    const previous = scenarios.at(index < 0 ? scenarios.length : index)
    if ((previous?.version ?? null) !== expectedVersion) conflict("The scenario changed. Reload it before editing.")
    if (newProcessFlowId && (previous?.processFlowId || flows.has(newProcessFlowId))) conflict("The scenario already has a process flow.")
    if (newProcessFlowId) flows.set(newProcessFlowId, { flow: { id: newProcessFlowId, name: title, parentFlowId: null, position: null, structureVersion: 0 },
      steps: [], directChildPositions: [] })
    const saved: Scenario = { id, title, narrative: { ...narrative, placement: narrative.placement ?? null, processDiagram: narrative.processDiagram || null },
      processFlowId: newProcessFlowId ?? previous?.processFlowId ?? null, version: (previous?.version ?? -1) + 1 }
    scenarios.splice(index < 0 ? scenarios.length : index, 1, saved)
    return saved
  }

  function saveFlow({ id, name, expectedVersion, steps }: SaveFlowRequest): FlowResult {
    const current = found(flows.get(id), "The process flow is unavailable.")
    if (current.flow.structureVersion !== expectedVersion) conflict("The model changed. Reload it before editing.")
    const others = current.steps.filter(step => !steps.some(edited => edited.id === step.id))
    const saved = { ...current, flow: { ...current.flow, name, structureVersion: expectedVersion + 1 },
      steps: [...others, ...steps.map(step => ({ ...step, retiredAtUtc: null }))].sort((a, b) => a.position - b.position) }
    flows.set(id, saved)
    return saved
  }

  return {
    ...memory,
    idempotentWrites,
    workspaces: ({ signal } = {}) => run("workspaces", undefined, signal, () => workspaces),
    domains: (request, { signal } = {}) => run("domains", request, signal, () => request.workspaceId === workspace.id ? domains : { domains: [] }),
    scenarios: (request, { signal } = {}) => run("scenarios", request, signal, () => scoped(request, { scenarios })),
    flow: (request, { signal } = {}) => run("flow", request, signal, () =>
      scoped(request, found(flows.get(request.flowId), "The process flow is unavailable."))),
    trace: (request, { signal } = {}) => run("trace", request, signal, () => scoped(request, request.scenarioId === [...links.keys()][0]
      ? designerParsers.trace(seed.trace, "") : { flows: [], steps: [], requirements: [], evidenceUnavailable: false, requirementWorkItems: {} })),
    implementation: implementation ? (request, { signal } = {}) => run("implementation", request, signal, () =>
      designerParsers.implementation(seed.implementation, "")) : undefined,
    workItems: workItems ? {
      providers: reachesProviders ? (request, { signal } = {}) => run("workItemProviders", request, signal, () => providers) : undefined,
      list: (request, { signal } = {}) => run("workItems", request, signal, () => ({ references: links.get(request.scenarioId) ?? [] })),
      link: reachesProviders ? (request, { signal } = {}) => write("linkWorkItem", request, signal, () => {
        const linked = links.get(request.scenarioId) ?? []
        const known = linked.find(reference => reference.item?.displayKey === request.locator)
        if (known) return known
        const reference = { referenceId: crypto.randomUUID(), item: { displayKey: request.locator, title: "Work item " + request.locator,
          url: "https://dev.azure.com/approved/_workitems/edit/" + request.locator, organization: "approved" } }
        links.set(request.scenarioId, [...linked, reference])
        return reference
      }) : undefined,
      unlink: (request, { signal } = {}) => write("unlinkWorkItem", request, signal, () => {
        links.set(request.scenarioId, (links.get(request.scenarioId) ?? []).filter(reference => reference.referenceId !== request.referenceId))
        return { removed: true }
      }),
    } : undefined,
    saveScenario: (request, { signal } = {}) => write("saveScenario", request, signal, () => scoped(request, structuredClone(saveScenario(request)))),
    reorderScenarios: (request, { signal } = {}) => write("reorderScenarios", request, signal, () => {
      const section = scoped(request, scenarios.filter(scenario => (scenario.narrative.placement?.section ?? "") === request.section))
      if (section.length !== request.order.length || section.some(scenario =>
        request.order.find(item => item.id === scenario.id)?.expectedVersion !== scenario.version)) conflict("The section's scenarios changed.")
      return { scenarios: request.order.map(({ id }, position) => {
        const scenario = section.find(item => item.id === id)!
        const { placement } = scenario.narrative
        if (placement && placement.position !== position) {
          scenario.narrative.placement = { ...placement, position }
          scenario.version++
        }
        return structuredClone(scenario)
      }) }
    }),
    saveFlow: (request, { signal } = {}) => write("saveFlow", request, signal, () => scoped(request, structuredClone(saveFlow(request)))),
  }
}

function found<T>(value: T | undefined, message: string) {
  if (value === undefined) throw new GatewayError("rejected", message)
  return value
}
