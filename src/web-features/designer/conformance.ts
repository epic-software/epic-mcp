import { equal, operationCases, refusal, settle, type ConformanceAnswer, type ConformanceCase, type ConformanceOptions, type OperationCall,
  type OperationCheck } from "../conformance.ts"
import type { CallOptions } from "../gateway.ts"
import { createWriteAttempt, refused } from "../write.ts"
import { designerFixtures, designerRecordedFixtures, designerWithheldImplementation } from "./fixtures.ts"
import type { DesignerGateway, DesignerWorkItems, LinkWorkItemRequest, ReorderScenariosRequest, SaveFlowRequest, SaveScenarioRequest,
  UnlinkWorkItemRequest } from "./gateway.ts"
import { designerParsers, traceParser, type DesignerOperation } from "./payloads.ts"

export type { ConformanceAnswer, ConformanceCase, ConformanceFailure } from "../conformance.ts"
export type ConformanceCall = OperationCall<DesignerOperation>
export type ConformanceServer = (call: ConformanceCall) => Promise<ConformanceAnswer>

export interface ConformanceTarget extends ConformanceOptions {
  /**
   * The adapter over a fake transport. The transport passes every request to the server, with the signal it was given,
   * turns an envelope into a successful answer and a failure into its own kind of failure, and passes a rejection on.
   */
  connect(server: ConformanceServer): DesignerGateway
  /** Whether the server lists the workspaces. Yes by default. */
  workspaces?: boolean
  /** Whether the server has implementation evidence. Without it the gateway has no `implementation`, and a trace has no updates. Yes by default. */
  implementation?: boolean
  /** Whether the server has work items. Without them the gateway has no `workItems`, and a trace has none either. Yes by default. */
  workItems?: boolean
  /**
   * Whether the server reaches a work-item provider. Without one `workItems` has `list` and `unlink` and lacks `providers` and
   * `link`. It counts only for a server with work items. Yes by default.
   */
  providers?: boolean
  /**
   * Whether the answer of a write holds what was saved. A server can also answer with a bare receipt. The adapter then reads the
   * saved record after the write, by the operation `scenarios`, `flow` or `workItems`, and the suite answers that read. Yes by default.
   */
  confirms?: boolean
}

const clone = structuredClone
const fixture = <K extends DesignerOperation>(operation: K) =>
  designerParsers[operation](clone(designerFixtures[operation]), "") as ReturnType<typeof designerParsers[K]>
const workspaceId = fixture("workspaces").workspaces[0].id
const domainId = fixture("domains").domains[0].id
const scope = { workspaceId, domainId }
const scenario = fixture("saveScenario")
const address = { ...scope, scenarioId: scenario.id }
const flow = fixture("saveFlow")
const reference = fixture("linkWorkItem")
const reordered = fixture("reorderScenarios").scenarios
const updateId = fixture("trace").requirements[0].latestUpdates[0].id

/** The edit that each fixture confirms. The view adds the operation ID. */
type Edit<Request> = Omit<Request, "operationId">
const edits = {
  saveScenario: { ...scope, id: scenario.id, title: scenario.title, narrative: scenario.narrative, expectedVersion: null,
    newProcessFlowId: scenario.processFlowId ?? undefined } satisfies Edit<SaveScenarioRequest>,
  reorderScenarios: { ...scope, section: reordered[0].narrative.placement?.section ?? "",
    order: reordered.map(({ id, version }) => ({ id, expectedVersion: version - 1 })) } satisfies Edit<ReorderScenariosRequest>,
  saveFlow: { ...scope, id: flow.flow.id, name: flow.flow.name, parentFlowId: flow.flow.parentFlowId, position: flow.flow.position,
    expectedVersion: flow.flow.structureVersion - 1, steps: flow.steps.filter(step => !step.retiredAtUtc)
      .map(({ id, label, description, position }) => ({ id, label, description, position })) } satisfies Edit<SaveFlowRequest>,
  linkWorkItem: { ...address, providerConnectionId: fixture("workItemProviders").connections[0].id,
    locator: reference.item?.displayKey ?? "" } satisfies Edit<LinkWorkItemRequest>,
  unlinkWorkItem: { ...address, referenceId: reference.referenceId } satisfies Edit<UnlinkWorkItemRequest>,
}
type WriteOperation = keyof typeof edits
type Send<Body> = (gateway: DesignerGateway, request: Body & { operationId: string }, options?: CallOptions) => Promise<unknown>

function read(operation: DesignerOperation, request: OperationCheck<DesignerGateway>["request"]): OperationCheck<DesignerGateway> {
  return { envelope: designerFixtures[operation], answer: fixture(operation), unusable: [{}, null, "<!doctype html>"], request }
}

/** A write is one edit, sent by the same rule as in the view. */
function write<K extends WriteOperation>(operation: K, send: Send<typeof edits[K]>): OperationCheck<DesignerGateway> {
  const body = edits[operation]
  return {
    ...read(operation, (gateway, options) => send(gateway, { ...clone(body), operationId: "conformance" }, options)),
    edit(gateway) {
      const attempt = createWriteAttempt()
      return () => attempt.send(clone(body), request => send(gateway, request))
    },
  }
}

function items(gateway: DesignerGateway): DesignerWorkItems {
  if (!gateway.workItems) throw new Error("The gateway has no work items. Say so with the option workItems.")
  return gateway.workItems
}

function present<T>(operation: T | undefined, option: string): T {
  if (operation === undefined) throw new Error("The gateway lacks an operation. Say so with the option " + option + ".")
  return operation
}

const model = {
  domains: read("domains", (gateway, options) => gateway.domains({ workspaceId }, options)),
  scenarios: read("scenarios", (gateway, options) => gateway.scenarios(scope, options)),
  flow: read("flow", (gateway, options) => gateway.flow({ ...scope, flowId: flow.flow.id }, options)),
  trace: read("trace", (gateway, options) => gateway.trace(address, options)),
  saveScenario: write("saveScenario", (gateway, request, options) => gateway.saveScenario(request, options)),
  reorderScenarios: write("reorderScenarios", (gateway, request, options) => gateway.reorderScenarios(request, options)),
  saveFlow: write("saveFlow", (gateway, request, options) => gateway.saveFlow(request, options)),
}
const workspaceChecks = { workspaces: read("workspaces", async (gateway, options) => present(gateway.workspaces, "workspaces")(options)) }
const implementationChecks = { implementation: read("implementation", async (gateway, options) =>
  present(gateway.implementation, "implementation")({ workspaceId, updateId }, options)) }
const providerChecks = {
  workItemProviders: read("workItemProviders", async (gateway, options) => present(items(gateway).providers, "providers")({ workspaceId }, options)),
  linkWorkItem: write("linkWorkItem", async (gateway, request, options) => present(items(gateway).link, "providers")(request, options)),
}
const workItemChecks = {
  workItems: read("workItems", async (gateway, options) => items(gateway).list(address, options)),
  unlinkWorkItem: write("unlinkWorkItem", async (gateway, request, options) => items(gateway).unlink(request, options)),
}

/** Where an adapter without the saved record in its receipt finds it, and what the server then holds. A removed link leaves nothing to read. */
const readBack: { [K in WriteOperation]?: { operation: DesignerOperation; envelope: unknown } } = {
  saveScenario: { operation: "scenarios", envelope: { scenarios: [designerFixtures.saveScenario] } },
  reorderScenarios: { operation: "scenarios", envelope: designerFixtures.reorderScenarios },
  saveFlow: { operation: "flow", envelope: designerFixtures.saveFlow },
  linkWorkItem: { operation: "workItems", envelope: { references: [designerFixtures.linkWorkItem] } },
}
const isWrite = (operation: DesignerOperation): operation is WriteOperation => Object.hasOwn(edits, operation)

/** What a host recorded, with the marks of a trace that is not complete. */
const recordedEnvelopes = { ...designerRecordedFixtures,
  trace: { ...designerRecordedFixtures.trace as object, moreEvidence: true, moreWorkItems: true } }

/** The recorded links of a host that keeps the address of an item and not the one of its service. */
const addressless = JSON.parse(JSON.stringify({ trace: designerRecordedFixtures.trace, workItems: designerRecordedFixtures.workItems }), function (this: object, key, value: unknown) {
  return key === "serviceUrl" && !("repositoryLocator" in this) ? undefined : value
}) as { trace: unknown; workItems: unknown }

/** The trace as a server without these parts sends it. */
function traceWithout({ implementation, workItems }: { implementation: boolean; workItems: boolean }) {
  const envelope = clone(designerFixtures.trace) as Record<string, unknown> & { requirements: Record<string, unknown>[] }
  if (!implementation) {
    delete envelope.evidenceUnavailable
    for (const link of envelope.requirements) delete link.latestUpdates
  }
  if (!workItems) delete envelope.requirementWorkItems
  return { envelope, answer: traceParser({ implementation, workItems })(clone(envelope), "") }
}

/**
 * What every adapter of `DesignerGateway` has to do, whatever its transport is. The cases belong to no test runner:
 * register each one under its name and await `run`, which rejects with the first difference.
 */
export function designerConformance({ connect, workspaces = true, implementation = true, workItems = true,
  providers: reachesProviders = true, confirms = true, ...options }: ConformanceTarget): ConformanceCase[] {
  const providers = workItems && reachesProviders
  /** Answers the read that follows a bare receipt, so a case sees the write alone. */
  function connected(server: ConformanceServer, saved: (operation: WriteOperation) => ConformanceAnswer | undefined = operation => {
    const known = readBack[operation]
    return known && { envelope: known.envelope }
  }) {
    if (confirms) return connect(server)
    let last: WriteOperation | undefined
    return connect(async call => {
      const answer = last && readBack[last]?.operation === call.operation ? saved(last) : undefined
      if (answer) return clone(answer)
      last = isWrite(call.operation) ? call.operation : undefined
      return server(call)
    })
  }

  const cases = operationCases<DesignerGateway, DesignerOperation>(connected, {
    ...workspaces && workspaceChecks,
    ...model,
    trace: { ...model.trace, ...traceWithout({ implementation, workItems }) },
    ...implementation && implementationChecks,
    ...providers && providerChecks,
    ...workItems && workItemChecks,
  }, options)
  function check(name: string, run: () => Promise<void>) { cases.push({ name, run }) }

  for (const [option, served, member, name] of [
    ["workspaces", workspaces, "workspaces", "the workspaces"],
    ["implementation", implementation, "implementation", "implementation evidence"],
    ["workItems", workItems, "workItems", "work items"],
  ] as const) if (!served) check("the gateway leaves out " + name, async () => {
    if (connected(async () => ({ envelope: null }))[member] !== undefined)
      throw new Error("The gateway has " + member + ", but the option " + option + " says that its server does not.")
  })

  if (workItems && !providers) check("the gateway leaves out work-item providers and new links", async () => {
    const { providers, link } = items(connected(async () => ({ envelope: null })))
    if (providers !== undefined || link !== undefined)
      throw new Error("The gateway has providers or link in workItems, but the option providers says that its server reaches no provider.")
  })

  for (const [operation, served, request] of [
    ["trace", implementation || workItems, model.trace.request],
    ["implementation", implementation, implementationChecks.implementation.request],
    ["workItems", workItems, workItemChecks.workItems.request],
  ] as const) if (served) check(operation + " returns every member of what a host recorded", async () => {
    const outcome = await settle(request(connected(async () => ({ envelope: clone(recordedEnvelopes[operation]) }))))
    if (outcome.status === "rejected") throw new Error("The adapter refused a recorded answer.", { cause: outcome.reason })
    const parser = operation === "trace" ? traceParser({ implementation, workItems }) : designerParsers[operation]
    equal(outcome.value, parser(clone(recordedEnvelopes[operation]), ""), "the value")
  })

  if (implementation) check("implementation tells that source texts are withheld from the reader", async () => {
    const outcome = await settle(implementationChecks.implementation.request(connected(async () => ({ envelope: clone(designerWithheldImplementation) }))))
    if (outcome.status === "rejected") throw new Error("The adapter refused a recorded answer.", { cause: outcome.reason })
    equal(outcome.value, { ...designerParsers.implementation(clone(designerWithheldImplementation), ""), excerptsWithheld: true }, "the value")
  })

  if (workItems) for (const [operation, request, envelope] of [
    ["trace", model.trace.request, addressless.trace], ["workItems", workItemChecks.workItems.request, addressless.workItems],
  ] as const) check(operation + " returns a recorded work item without the address of its service", async () => {
    const outcome = await settle(request(connected(async () => ({ envelope: clone(envelope) }))))
    if (outcome.status === "rejected") throw new Error("The adapter refused a recorded answer.", { cause: outcome.reason })
    const parser = operation === "trace" ? traceParser({ implementation, workItems }) : designerParsers.workItems
    equal(outcome.value, parser(clone(envelope), ""), "the value")
  })

  /** Runs one request against an answer about another record. */
  async function mistaken({ request }: OperationCheck<DesignerGateway>, envelope: unknown) {
    refusal(await settle(request(connected(async () => ({ envelope: clone(envelope) }), () => ({ envelope })))), { kind: "invalid-response" })
  }
  const otherFlow = { ...designerFixtures.flow as object, flow: { ...flow.flow, id: "another" } }
  const otherScenario = { ...designerFixtures.saveScenario as object, id: "another" }
  check("flow refuses an answer about another flow", () => mistaken(model.flow, otherFlow))
  if (options.writes !== false) {
    check("saveScenario refuses an answer about another scenario", () => mistaken(model.saveScenario, confirms ? otherScenario : { scenarios: [otherScenario] }))
    check("saveFlow refuses an answer about another flow", () => mistaken(model.saveFlow, otherFlow))
    check("reorderScenarios refuses an answer without a scenario of the order", () => mistaken(model.reorderScenarios,
      { scenarios: (designerFixtures.reorderScenarios as { scenarios: object[] }).scenarios.map((row, index) => index === 0 ? { ...row, id: "another" } : row) }))
  }

  if (!confirms && options.writes !== false) for (const operation of Object.keys(readBack) as WriteOperation[]) {
    const write = operation === "linkWorkItem" ? providers && providerChecks.linkWorkItem : model[operation as keyof typeof model]
    if (write) check(operation + " does not call a saved edit refused when it cannot be read back", async () => {
      const sent: DesignerOperation[] = []
      const gateway = connected(async call => {
        sent.push(call.operation)
        return { envelope: clone(designerFixtures[call.operation]) }
      }, () => ({ failure: { kind: "rejected", message: "The workspace is unavailable.", code: "MOD404" } }))
      const outcome = await settle(write.request(gateway))
      if (outcome.status === "fulfilled" || refused(outcome.reason)) throw new Error("The adapter settled a write whose result it could not read.")
      equal(sent, [operation], "the writes that were sent")
    })
  }

  return cases
}
