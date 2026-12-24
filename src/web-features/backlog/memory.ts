import { GatewayError } from "../errors.ts"
import { backlogFixtures } from "./fixtures.ts"
import type { BacklogGateway, BacklogRequirementRequest } from "./gateway.ts"
import { backlogCatalog, backlogParsers, type BacklogOperation, type Change, type EditIdentity, type View } from "./payloads.ts"

export interface BacklogMemory extends BacklogGateway {
  /** Every call that reached the gateway, in order. */
  readonly calls: readonly { operation: BacklogOperation; request?: unknown }[]
  /** Lets the next call of this operation fail. With `applied` the write takes effect first, as when only its reply was lost. */
  failNext(operation: BacklogOperation, failure: GatewayError, options?: { applied?: boolean }): void
}

/**
 * A Backlog that lives in memory, for component tests. It starts with the plans of the fixtures and applies edits to them.
 * It does not assess them: progress, readiness and the current scope stay those of the fixture, because the server owns those rules.
 * With `idempotentRequirementSave` it keeps the operation ID of a requirement save, as it always does for a change and a decision.
 */
export function createBacklogMemory({ idempotentRequirementSave = false }: Pick<BacklogGateway, "idempotentRequirementSave"> = {}): BacklogMemory {
  const catalog = backlogCatalog(backlogParsers.catalog(backlogFixtures.catalog, ""))
  const seed = structuredClone(backlogParsers.read(backlogFixtures.read, "").data)
  const { workspaceId } = seed
  const empty: View = { ...seed, progress: [], readiness: [], currentScope: [], plan: { revision: 0, milestones: [], gates: [], items: [],
    scenarios: [], tests: [], evidence: [], decisions: [], baselines: [] } }
  const plans = new Map(seed.backlogs.map(({ id }) => [id, id === seed.backlogId ? seed : { ...structuredClone(empty), backlogId: id }]))
  const names = seed.backlogs
  const wording = seed.requirements
  const calls: { operation: BacklogOperation; request?: unknown }[] = []
  const failures = new Map<BacklogOperation, { failure: GatewayError; applied: boolean }>()
  const receipts = new Map<string, { request: string; receipt: unknown }>()
  let edits = 0

  async function run<T>(operation: BacklogOperation, request: unknown, signal: AbortSignal | undefined, answer: () => T): Promise<T> {
    signal?.throwIfAborted()
    calls.push({ operation, request: structuredClone(request) })
    // An answer always arrives later than the call, as over any transport.
    await Promise.resolve()
    signal?.throwIfAborted()
    const planned = failures.get(operation)
    failures.delete(operation)
    if (planned && !planned.applied) throw planned.failure
    const result = structuredClone(answer())
    if (planned) throw planned.failure
    return result
  }

  /** Answers an identical repeat with the first receipt, as the server does. Another edit under the same operation ID conflicts. */
  function once<T>(operationId: string, request: unknown, save: () => T): T {
    const body = JSON.stringify(request)
    const known = receipts.get(operationId)
    if (known && known.request !== body)
      throw new GatewayError("write-rejected", "This operation ID belongs to another edit.", { writeOutcome: "Rejected" })
    if (known) return known.receipt as T
    const receipt = save()
    receipts.set(operationId, { request: body, receipt })
    return receipt
  }

  function plan(workspace: string, backlogId: string) {
    const found = workspace === workspaceId ? plans.get(backlogId) : undefined
    if (!found) throw new GatewayError("rejected", "The requested workspace or backlog is unavailable.")
    return found
  }

  function admit(workspace: string, edit: EditIdentity) {
    const view = plan(workspace, edit.backlogId)
    if (view.version !== edit.expectedVersion)
      throw new GatewayError("write-rejected", "The plan changed. Refresh before saving.", { writeOutcome: "Rejected" })
    return view
  }

  function record(view: View, operationId: string, backlogId = view.backlogId) {
    view.plan.revision++
    view.version = "version-" + ++edits
    return { workspaceId, operationId, revision: view.plan.revision, backlogId }
  }

  function apply(view: View, operationId: string, change: Change) {
    const stamp = { actor: "reviewer", recordedAt: "2026-01-01T00:00:00+00:00" }
    if ("createBacklog" in change) {
      names.push({ id: operationId, name: change.createBacklog })
      const created = { ...structuredClone(empty), backlogId: operationId }
      plans.set(operationId, created)
      return record(created, operationId)
    }
    if ("renameBacklog" in change) names.find(name => name.id === view.backlogId)!.name = change.renameBacklog
    else if ("item" in change) put(view.plan.items, change.item)
    else if ("milestone" in change) put(view.plan.milestones, change.milestone)
    else if ("gate" in change) put(view.plan.gates, change.gate)
    else if ("test" in change) put(view.plan.tests, change.test)
    else if ("scenario" in change) {
      const { requirementId, domainId, scenarioId } = change.scenario
      const others = view.plan.scenarios.filter(link => link.requirementId !== requirementId || link.domainId !== domainId || link.scenarioId !== scenarioId)
      view.plan.scenarios = [...others, change.scenario]
    }
    else if ("evidence" in change) view.plan.evidence.push({ ...stamp, observation: change.evidence, scope: "" })
    else view.plan.baselines.push({ ...stamp, ...change.baseline, scope: [] })
    return record(view, operationId)
  }

  return {
    idempotentRequirementSave,
    calls,
    failNext(operation, failure, { applied = false } = {}) { failures.set(operation, { failure, applied }) },
    catalog: ({ signal } = {}) => run("catalog", undefined, signal, () => catalog),
    read: (request, { signal } = {}) => run("read", request, signal, () =>
      ({ ...plan(request.workspaceId, request.backlogId ?? seed.backlogId), backlogs: names, requirements: wording })),
    change: (request, { signal } = {}) => run("change", request, signal, () => {
      const { operationId } = request.change
      return once(operationId, request, () => apply(admit(request.workspaceId, request.change), operationId, structuredClone(request.change)))
    }),
    decide: (request, { signal } = {}) => run("decide", request, signal, () => {
      const { milestoneId, gateId, outcome, reason, expectedScope, operationId } = request.decision
      return once(operationId, request, () => {
        const view = admit(request.workspaceId, request.decision)
        view.plan.decisions.push({ milestoneId, gateId, outcome, reason, scope: expectedScope, actor: "reviewer", recordedAt: "2026-01-01T00:00:00+00:00" })
        return record(view, operationId)
      })
    }),
    saveRequirement: (request, { signal } = {}) => run("saveRequirement", request, signal, () => {
      const save = () => saveWording(request)
      return idempotentRequirementSave ? once(request.requirement.operationId, request, save) : save()
    }),
  }

  function saveWording(request: BacklogRequirementRequest) {
    const { id, description, expectedVersion, operationId } = request.requirement
    plan(request.workspaceId, seed.backlogId)
    // The server stores an ID in capitals and returns that form.
    const canonical = id.toUpperCase()
    const row = wording.find(requirement => requirement.id === canonical)
    // Without a version the server creates the requirement, or reuses the one that has exactly this wording.
    if (row?.descriptionVersion && expectedVersion === null && row.description === description)
      return { workspaceId, operationId, submittedId: id, requirement: { ...row, descriptionVersion: row.descriptionVersion } }
    if ((row?.descriptionVersion ?? null) !== expectedVersion)
      throw new GatewayError("write-rejected", "The requirement changed. Refresh before saving.", { writeOutcome: "Rejected" })
    const requirement = { id: canonical, description, descriptionVersion: "wording-" + ++edits }
    put(wording, requirement)
    // Every plan of the workspace shows the shared wording, so an open edit of any of them is out of date.
    for (const view of plans.values()) view.version = "version-" + edits
    return { workspaceId, operationId, submittedId: id, requirement }
  }
}

function put<T extends { id: string }>(rows: T[], row: T) {
  const index = rows.findIndex(({ id }) => id === row.id)
  if (index < 0) rows.push(row)
  else rows[index] = row
}
