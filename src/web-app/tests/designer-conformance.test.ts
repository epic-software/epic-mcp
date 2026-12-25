import assert from "node:assert/strict"
import { test } from "node:test"
import { GatewayError, type WriteOutcome } from "@epic/web-features/errors"
import { designerConformance, type ConformanceAnswer, type ConformanceCall, type ConformanceFailure, type ConformanceServer,
  type ConformanceTarget } from "@epic/web-features/designer/conformance"
import type { DesignerGateway } from "@epic/web-features/designer/gateway"
import { confirmedOrder, traceParser } from "@epic/web-features/designer/payloads"
import { connectedDesignerStorage, mcpConnectedDesignerGateway, mcpDesignerGateway } from "../src/features/designer/gateway.ts"
import { createToolClient, type ToolBridge, type ToolResult } from "../src/tools/tool-client.ts"

const operations: Record<string, ConformanceCall["operation"]> = {
  designer_workspace_list: "workspaces", designer_domain_list: "domains", designer_scenario_list: "scenarios", designer_flow_read: "flow",
  designer_scenario_trace: "trace", designer_implementation_update_read: "implementation", designer_work_item_provider_list: "workItemProviders",
  designer_scenario_work_item_list: "workItems", designer_scenario_save: "saveScenario", designer_scenario_reorder: "reorderScenarios",
  designer_flow_save: "saveFlow", designer_scenario_work_item_link: "linkWorkItem", designer_scenario_work_item_unlink: "unlinkWorkItem",
}
const writes = ["saveScenario", "reorderScenarios", "saveFlow", "linkWorkItem", "unlinkWorkItem"] as const

/** The failure as the Epic server, the MCP host or the connection produces it. */
function failed({ kind, message, code, writeOutcome }: ConformanceFailure): ToolResult {
  if (kind === "transport") throw new TypeError(message)
  if (kind === "host-refused") throw Object.assign(new Error("MCP error -32000: " + message), { code: -32000 })
  return { isError: true, content: [{ type: "text", text: message }], _meta: { "epic/failure": { code, writeOutcome } } }
}

function bridge(server: ConformanceServer): ToolBridge {
  return {
    async callServerTool({ name }, options) {
      const answer: ConformanceAnswer = await server({ operation: operations[name], signal: options?.signal })
      return "failure" in answer ? failed(answer.failure)
        : { content: [], structuredContent: answer.envelope as ToolResult["structuredContent"] }
    },
  }
}

const standard: ConformanceTarget = { connect: server => mcpDesignerGateway(bridge(server)), hosted: true }
for (const { name, run } of designerConformance(standard)) test("the MCP adapter of Designer conforms: " + name, run)

const names = (target: ConformanceTarget) => designerConformance(target).map(({ name }) => name)
async function failures(target: ConformanceTarget) {
  const failed: string[] = []
  for (const { name, run } of designerConformance(target)) await run().catch(() => failed.push(name))
  return failed
}

/** The MCP adapter with some operations changed on the way to the caller. */
function adapted(change: (gateway: DesignerGateway, bridge: ToolBridge) => Partial<DesignerGateway>): ConformanceTarget {
  return { ...standard, connect(server) {
    const connection = bridge(server)
    const gateway = mcpDesignerGateway(connection)
    return { ...gateway, ...change(gateway, connection) }
  } }
}

test("the conformance options of Designer default to every case", () => {
  assert.equal(names(standard).length, 121)
  assert.equal(new Set(names(standard)).size, 121)
  assert.deepEqual(names({ ...standard, writes: true, wording: true, workspaces: true, implementation: true, workItems: true, providers: true, confirms: true }), names(standard))
})

test("a Designer adapter without evidence, work items and workspaces leaves those operations out and still reads the requirements", async () => {
  const parse = traceParser({ implementation: false, workItems: false })
  const absent = { implementation: false, workItems: false, workspaces: false }
  const smaller = adapted((_, connection) => ({ implementation: undefined, workItems: undefined, workspaces: undefined,
    trace: (request, { signal } = {}) => createToolClient(connection).call("designer_scenario_trace", { ...request }, parse, { signal }) }))
  assert.deepEqual(await failures({ ...smaller, ...absent }), [])
  assert.deepEqual(names({ ...smaller, ...absent }).filter(name => name.startsWith("the gateway")),
    ["the gateway leaves out the workspaces", "the gateway leaves out implementation evidence", "the gateway leaves out work items"])
  // The options are claims that the suite checks, in both directions.
  assert.deepEqual(await failures({ ...standard, ...absent }), ["trace returns the value of its envelope",
    "the gateway leaves out the workspaces", "the gateway leaves out implementation evidence", "the gateway leaves out work items"])
  assert.ok((await failures(smaller)).includes("implementation returns the value of its envelope"))
})

test("a Designer adapter whose server reaches no provider lists and removes the recorded links and makes none", async () => {
  const recorded = adapted(gateway => ({ workItems: { list: gateway.workItems!.list, unlink: gateway.workItems!.unlink } }))
  assert.deepEqual(await failures({ ...recorded, providers: false }), [])
  assert.deepEqual(names({ ...recorded, providers: false }).filter(name => /linkWorkItem|workItemProviders|provider/i.test(name) && !name.startsWith("unlink")),
    ["the gateway leaves out work-item providers and new links"])
  assert.deepEqual(await failures({ ...standard, providers: false }), ["the gateway leaves out work-item providers and new links"])
  assert.ok((await failures(recorded)).includes("linkWorkItem returns the value of its envelope"))
})

test("a Designer adapter that takes a left-out source text for an empty one, or drops the marks and the recorder, fails", async () => {
  const careless = adapted(gateway => ({
    implementation: async (...args) => ({ locations: (await gateway.implementation!(...args)).locations.map(row => ({ ...row, excerpt: row.excerpt ?? "" })) }),
    trace: async (...args) => ({ ...await gateway.trace(...args), moreEvidence: undefined }),
    workItems: { ...gateway.workItems!, list: async (...args) => ({ references: (await gateway.workItems!.list(...args)).references
      .map(({ referenceId, item }) => ({ referenceId, item })) }) },
  }))
  const failed = await failures(careless)
  for (const operation of ["trace", "implementation", "workItems"])
    assert.ok(failed.includes(operation + " returns every member of what a host recorded"), operation)
})

test("a read-only Designer adapter skips the write cases and has to refuse every write itself", async () => {
  const refuse = async () => { throw new GatewayError("write-rejected", "Designer is read-only here.", { writeOutcome: "NotCommitted" }) }
  const readOnly = adapted(gateway => ({ saveScenario: refuse, reorderScenarios: refuse, saveFlow: refuse,
    workItems: { ...gateway.workItems!, link: refuse, unlink: refuse } }))
  assert.deepEqual(await failures({ ...readOnly, writes: false }), [])
  assert.deepEqual(await failures({ ...standard, writes: false }), writes.map(write => write + " is refused without a request"))
})

test("a Designer adapter may report its own code for an outcome", async () => {
  const codes: Record<WriteOutcome, string> = { Rejected: "refused", NotCommitted: "not-saved", Unknown: "unclear" }
  assert.deepEqual(await failures({ ...standard, codes }), [])
  const vague = adapted(gateway => ({ saveFlow: (...args) => gateway.saveFlow(...args).catch((failure: GatewayError) => {
    throw new GatewayError(failure.kind, failure.message, { writeOutcome: failure.writeOutcome })
  }) }))
  assert.deepEqual((await failures({ ...vague, codes })).filter(name => /write outcome/.test(name)).length, 3)
})

test("a Designer adapter that calls a lost write not committed fails the case of the repeat", async () => {
  const eager = adapted(gateway => ({ saveScenario: (...args) => gateway.saveScenario(...args).catch((failure: GatewayError) => {
    throw failure.kind === "transport" ? new GatewayError("write-rejected", failure.message, { writeOutcome: "NotCommitted" }) : failure
  }) }))
  assert.deepEqual(await failures(eager), ["saveScenario reports a failure of the kind transport",
    "saveScenario stays unknown when a repeat of an unknown attempt is refused"])
})

test("a Designer adapter whose server answers a write with a receipt reads the saved record back", async () => {
  /** Reads after a write. A read that fails says nothing about the write, so its outcome is unknown. */
  function receipts(settled: (failure: unknown) => unknown) {
    const back = <T>(read: Promise<T>) => read.catch((failure: unknown) => { throw settled(failure) })
    return adapted(gateway => ({
      async saveScenario(request, options) {
        await gateway.saveScenario(request, options)
        const { scenarios } = await back(gateway.scenarios({ workspaceId: request.workspaceId, domainId: request.domainId }, options))
        const saved = scenarios.find(({ id }) => id === request.id)
        if (!saved) throw new GatewayError("invalid-response", "The scenario save was not confirmed.")
        return saved
      },
      async reorderScenarios(request, options) {
        await gateway.reorderScenarios(request, options)
        return confirmedOrder(await back(gateway.scenarios({ workspaceId: request.workspaceId, domainId: request.domainId }, options)), request.order)
      },
      async saveFlow(request, options) {
        await gateway.saveFlow(request, options)
        return back(gateway.flow({ workspaceId: request.workspaceId, domainId: request.domainId, flowId: request.id }, options))
      },
      workItems: { ...gateway.workItems!, async link(request, options) {
        await gateway.workItems!.link!(request, options)
        const { workspaceId, domainId, scenarioId } = request
        const { references } = await back(gateway.workItems!.list({ workspaceId, domainId, scenarioId }, options))
        return references.find(({ item }) => item?.displayKey === request.locator)!
      } },
    }))
  }
  const careful = receipts(failure => new GatewayError("rejected", (failure as Error).message, { cause: failure, writeOutcome: "Unknown" }))
  assert.deepEqual(await failures({ ...careful, confirms: false }), [])
  assert.equal(names({ ...careful, confirms: false }).length, 125)
  const hasty = receipts(failure => new GatewayError("write-rejected", (failure as Error).message, { cause: failure, writeOutcome: "NotCommitted" }))
  assert.deepEqual((await failures({ ...hasty, confirms: false })).length, 4)
})

type Read = "workspaces" | "domains" | "scenarios" | "flow" | "trace" | "implementation" | "workItems"

/**
 * The adapter for the models of the host over the server of a connected PC. That server reads the storage a call names
 * and states in its answer which storage that was. The suite compares an answer with the envelope it served, so the
 * member is taken out again where the envelope of the suite had none. `answering` is the storage the server states.
 */
function hostModelsGateway(server: ConformanceServer, answering: string = connectedDesignerStorage): DesignerGateway {
  const stated = new Set<string>()
  const gateway = mcpConnectedDesignerGateway({
    async callServerTool({ name, arguments: args }, options) {
      assert.equal(args?.storage, connectedDesignerStorage, name)
      const answer: ConformanceAnswer = await server({ operation: operations[name], signal: options?.signal })
      if ("failure" in answer) return failed(answer.failure)
      const envelope = answer.envelope as ToolResult["structuredContent"]
      if (!envelope || typeof envelope !== "object" || "storage" in envelope) return { content: [], structuredContent: envelope }
      stated.add(operations[name])
      return { content: [], structuredContent: { ...envelope, storage: answering } }
    },
  })
  async function served<T extends object>(operation: Read, answer: Promise<T>): Promise<T> {
    const { storage, ...record } = await answer as T & { storage?: unknown }
    return (stated.has(operation) ? record : { ...record, storage }) as T
  }
  return {
    ...gateway,
    workspaces: options => served("workspaces", gateway.workspaces(options)),
    domains: (request, options) => served("domains", gateway.domains(request, options)),
    scenarios: (request, options) => served("scenarios", gateway.scenarios(request, options)),
    flow: (request, options) => served("flow", gateway.flow(request, options)),
    trace: (request, options) => served("trace", gateway.trace(request, options)),
    implementation: (request, options) => served("implementation", gateway.implementation(request, options)),
    workItems: { ...gateway.workItems!, list: (request, options) => served("workItems", gateway.workItems!.list(request, options)) },
  }
}

// The models of the host are read-only in the view, and the provider connections of the PC say nothing about them.
const hostModels: ConformanceTarget = { connect: hostModelsGateway, hosted: true, writes: false, providers: false }
for (const { name, run } of designerConformance(hostModels)) test("the MCP adapter of Designer for the models of the host conforms: " + name, run)

test("the adapter for the models of the host refuses every answer that another storage gave", async () => {
  const local: ConformanceTarget = { ...hostModels, connect: server => hostModelsGateway(server, "local") }
  const failed = await failures(local)
  for (const operation of ["workspaces", "domains", "scenarios", "flow", "trace", "implementation", "workItems"])
    assert.ok(failed.includes(operation + " returns the value of its envelope"), operation)
})
