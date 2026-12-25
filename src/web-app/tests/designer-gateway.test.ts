import { ToolError } from "../src/tools/tool-client.ts"
import assert from "node:assert/strict"
import { test } from "node:test"

import { GatewayError } from "@epic/web-features/errors"
import { callDesigner, mcpConnectedDesignerGateway, mcpDesignerGateway, type DesignerResults } from "../src/features/designer/gateway.ts"

type Tool = keyof DesignerResults

// Complete results as the server sends them: null members are written, never left out.
const narrative = { businessPurpose: "Handle an order.", startingFacts: { preconditions: ["Order data is available."], assumptions: [] },
  interaction: { participant: "Sales", trigger: "A request arrives", informationUsed: [], actions: [] },
  successfulOutcome: ["The order is recorded."],
  alternativeOutcomes: [{ title: "Invalid connection", outcome: "Create a CRM task.", unresolved: null }],
  openQuestions: [{ question: "When is the order ready?", blocks: "The handoff." }], sourceSections: "Orders",
  placement: { section: "Intake", group: null, sectionOrder: 0, position: 1, isGroupOverview: false }, processDiagram: null }
const scenario = { workspaceId: "workspace", domainId: "pricing", id: "order", title: "Handle order", narrative, processFlowId: null, version: 3 }
const flow = { id: "flow", name: "Order", parentFlowId: null, position: null, structureVersion: 2 }
const step = { id: "step", processFlowId: "flow", label: "Read order", description: "Read the saved order.", position: 0,
  retiredAtUtc: null, descriptionVersion: "v1" }
const flowResult = { flow, steps: [step], directChildPositions: [1] }
const reference = { referenceId: "reference", item: { externalId: "42", displayKey: "42", title: "Accept validated orders",
  url: "https://dev.azure.com/example/Orders/_workitems/edit/42", organization: "example" } }
const update = { id: "update", stepId: "step", requirementId: "ORDER-01",
  source: { id: "source", workspaceId: "workspace", providerConnectionId: "connection", provider: "AzureDevOps",
    providerOrganization: "example", nativeRepositoryId: "7", repositoryLocator: "Orders/order-service", repositoryName: "Order service" },
  baseline: { refName: "refs/heads/main", scannedHeadCommit: "2f7dc399", scannedAtUtc: "2026-11-28T11:00:00+00:00" },
  assessment: "Partial", summary: "The handler preserves the delivery point.", gaps: null, recordedAtUtc: "2026-11-28T11:05:00+00:00",
  recordedBy: "Reviewer", sequence: 1, earlierRequirementWording: false, earlierStepWording: true }

const valid: Record<Tool, unknown> = {
  designer_workspace_list: { workspaces: [{ id: "workspace", code: "W", name: "Workspace" }] },
  designer_domain_list: { domains: [{ id: "pricing", workspaceId: "workspace", name: "Pricing", purpose: "Model pricing.", scope: "",
    exclusions: "", notes: "", reviewStatus: "Draft", version: 1 }] },
  designer_scenario_list: { scenarios: [scenario] },
  designer_scenario_reorder: { scenarios: [{ ...scenario, version: 4 }] },
  designer_scenario_save: { ...scenario, narrative: { ...narrative, placement: null, processDiagram: "flowchart TD" }, processFlowId: "flow" },
  designer_flow_read: flowResult,
  designer_flow_save: { flow: { ...flow, parentFlowId: "parent", position: 2 },
    steps: [{ ...step, retiredAtUtc: "2026-11-29T09:00:00+00:00" }], directChildPositions: [] },
  designer_scenario_trace: { scenario, flows: [flow], steps: [step],
    requirements: [{ stepId: "step", requirement: { id: "ORDER-01", description: "Keep the delivery point.", descriptionVersion: "v1" },
      unlinkedAtUtc: null, latestUpdates: [update] }],
    evidenceUnavailable: false, requirementWorkItems: { "ORDER-01": [reference, { referenceId: "unavailable", item: null }] } },
  designer_implementation_update_read: { update, reviewedRequirementDescription: "Keep the delivery point.",
    reviewedStepDescription: "Read the saved order.",
    locations: [{ gitRepositorySourceId: "source", relativePath: "src/Orders.cs", startLine: 1, endLine: 2, excerpt: "return order;",
      lastChangedCommit: "1ea92a64", explanation: "Copies the order.", archiveEntryPath: null }] },
  designer_work_item_provider_list: { connections: [{ id: "connection", provider: "AzureDevOps", serviceUrl: "https://dev.azure.com/example" }] },
  designer_scenario_work_item_list: { references: [reference] },
  designer_scenario_work_item_link: reference,
  designer_scenario_work_item_unlink: { removed: true },
}
const tools = Object.keys(valid) as Tool[]

function call(tool: Tool, answer: Awaited<ReturnType<Parameters<typeof callDesigner>[0]["callServerTool"]>>) {
  return callDesigner({
    async callServerTool(request) {
      assert.equal(request.name, tool)
      return answer
    },
  }, tool, {})
}

function read(tool: Tool, result: unknown) {
  return call(tool, { content: [], structuredContent: result as Record<string, unknown> })
}

/** A copy of the valid result of one tool with one member replaced. The path uses dots, also for list positions. */
function damaged(tool: Tool, path: string, value: unknown) {
  const result = JSON.parse(JSON.stringify(valid[tool])) as Record<string, unknown>
  const keys = path.split(".")
  let target = result
  for (const key of keys.slice(0, -1)) target = target[key] as Record<string, unknown>
  if (value === undefined) delete target[keys.at(-1)!]
  else target[keys.at(-1)!] = value
  return result
}

test("every Designer result the server sends today is accepted unchanged, including members the app does not declare", async () => {
  for (const tool of tools) assert.deepEqual(await read(tool, valid[tool]), valid[tool], tool)
})

test("a Designer call sends the tool name, its arguments and the caller's signal", async () => {
  const { signal } = new AbortController()
  const args = { workspaceId: "workspace", domainId: "pricing" }
  await callDesigner({
    async callServerTool(request, options) {
      assert.deepEqual(request, { name: "designer_scenario_list", arguments: args })
      assert.equal(options?.signal, signal)
      return { content: [], structuredContent: { scenarios: [] } }
    },
  }, "designer_scenario_list", args, signal)
})

const mismatches: [tool: Tool, path: string, value: unknown, message: RegExp][] = [
  ["designer_domain_list", "domains", {}, /designer_domain_list: domains must be a list, received an object/],
  ["designer_scenario_list", "scenarios.0.processFlowId", undefined, /designer_scenario_list: scenarios\[0\]\.processFlowId must be text, received nothing/],
  ["designer_scenario_list", "scenarios.0.narrative.placement.isGroupOverview", undefined, /narrative\.placement\.isGroupOverview must be true or false, received nothing/],
  ["designer_scenario_list", "scenarios.0.narrative.alternativeOutcomes.0.unresolved", undefined, /narrative\.alternativeOutcomes\[0\]\.unresolved must be text, received nothing/],
  ["designer_scenario_list", "scenarios.0.narrative.startingFacts.preconditions", "Order data", /startingFacts\.preconditions must be a list, received "Order data"/],
  ["designer_scenario_reorder", "scenarios.0.version", "4", /designer_scenario_reorder: scenarios\[0\]\.version must be a number, received "4"/],
  ["designer_scenario_save", "narrative", undefined, /designer_scenario_save: narrative must be an object, received nothing/],
  ["designer_scenario_save", "narrative.interaction.participant", null, /narrative\.interaction\.participant must be text, received null/],
  ["designer_flow_read", "flow.structureVersion", undefined, /designer_flow_read: flow\.structureVersion must be a number, received nothing/],
  ["designer_flow_read", "steps.0.retiredAtUtc", undefined, /steps\[0\]\.retiredAtUtc must be text, received nothing/],
  ["designer_flow_read", "directChildPositions.0", "1", /directChildPositions\[0\] must be a number, received "1"/],
  ["designer_flow_save", "steps", null, /designer_flow_save: steps must be a list, received null/],
  ["designer_scenario_trace", "requirements.0.latestUpdates.0.assessment", "Verified", /requirements\[0\]\.latestUpdates\[0\]\.assessment must be one of Implemented, Partial, NoImplementationFound, received "Verified"/],
  ["designer_scenario_trace", "requirements.0.latestUpdates.0.assessment", 1, /latestUpdates\[0\]\.assessment must be one of Implemented, Partial, NoImplementationFound, received 1/],
  ["designer_scenario_trace", "flows.0.parentFlowId", undefined, /designer_scenario_trace: flows\[0\]\.parentFlowId must be text, received nothing/],
  ["designer_scenario_trace", "evidenceUnavailable", undefined, /evidenceUnavailable must be true or false, received nothing/],
  ["designer_scenario_trace", "requirementWorkItems", [], /requirementWorkItems must be an object, received a list/],
  ["designer_scenario_trace", "requirementWorkItems.ORDER-01.0.item.url", undefined, /requirementWorkItems\.ORDER-01\[0\]\.item\.url must be text, received nothing/],
  ["designer_implementation_update_read", "locations.0.archiveEntryPath", undefined, /designer_implementation_update_read: locations\[0\]\.archiveEntryPath must be text, received nothing/],
  ["designer_implementation_update_read", "locations.0.startLine", "1", /locations\[0\]\.startLine must be a number, received "1"/],
  ["designer_work_item_provider_list", "connections.0.serviceUrl", undefined, /designer_work_item_provider_list: connections\[0\]\.serviceUrl must be text, received nothing/],
  ["designer_scenario_work_item_list", "references.0.referenceId", 7, /designer_scenario_work_item_list: references\[0\]\.referenceId must be text, received 7/],
  ["designer_scenario_work_item_link", "item", undefined, /designer_scenario_work_item_link: item must be an object, received nothing/],
  ["designer_scenario_work_item_unlink", "removed", undefined, /designer_scenario_work_item_unlink: removed must be one of true, received nothing/],
  ["designer_scenario_work_item_unlink", "removed", false, /designer_scenario_work_item_unlink: removed must be one of true, received false/],
]

for (const [tool, path, value, message] of mismatches) {
  test(`a ${tool} result with a wrong ${path} is refused at the gateway with one error that names the member`, async () => {
    await assert.rejects(read(tool, damaged(tool, path, value)), error => {
      assert.ok(error instanceof Error)
      assert.match(error.message, /^The Epic server returned unexpected data for /)
      assert.match(error.message, message)
      return true
    })
  })
}

test("a refused Designer workspace list preserves the host's message", async () => {
  const rejected = call("designer_workspace_list", { isError: true, content: [{ type: "text", text: "Workspace access is not authorized." }] })
  await assert.rejects(rejected, error => {
    assert.ok(error instanceof ToolError)
    assert.equal(error.kind, "rejected")
    assert.equal(error.message, "Workspace access is not authorized.")
    return true
  })
})

test("a Designer result of the wrong kind is refused before any member is read", async () => {
  await assert.rejects(read("designer_scenario_work_item_link", [reference]),
    /designer_scenario_work_item_link: the result must be an object, received a list/)
})

test("an unreadable result of a Designer write is an invalid response", async () => {
  const writes: Tool[] = ["designer_scenario_save", "designer_scenario_reorder", "designer_flow_save",
    "designer_scenario_work_item_link", "designer_scenario_work_item_unlink"]
  for (const tool of writes) {
    await assert.rejects(read(tool, { accepted: true }), error => {
      assert.ok(error instanceof Error)
      assert.ok(error instanceof ToolError, tool)
      assert.equal(error.kind, "invalid-response", tool)
      assert.match(error.message, /^The Epic server returned unexpected data for /, tool)
      return true
    })
  }
})

test("a Designer rejection keeps the tool's message and missing data identifies the invalid tool response", async () => {
  const rejected = call("designer_scenario_save", { isError: true, content: [{ type: "text", text: "The scenario changed." }],
    _meta: { "epic/writeOutcome": "Rejected" } })
  await assert.rejects(rejected, error => {
    assert.ok(error instanceof Error)
    assert.ok(error instanceof ToolError)
    assert.equal(error.kind, "write-rejected")
    assert.equal(error.message, "The scenario changed.")
    return true
  })
  await assert.rejects(call("designer_flow_read", { content: [] }), error => {
    assert.ok(error instanceof Error)
    assert.ok(error instanceof ToolError)
    assert.equal(error.kind, "invalid-response")
    assert.match(error.message, /unexpected data for designer_flow_read/)
    return true
  })
})

const place = { workspaceId: "workspace", domainId: "pricing" }
const scenarioPlace = { ...place, scenarioId: "order" }

/** Every read of the view, with the tool it calls and the arguments the view passes. */
const reads: [tool: Tool, args: object, read: (gateway: ReturnType<typeof mcpConnectedDesignerGateway>) => Promise<unknown>][] = [
  ["designer_workspace_list", {}, gateway => gateway.workspaces()],
  ["designer_domain_list", { workspaceId: "workspace" }, gateway => gateway.domains({ workspaceId: "workspace" })],
  ["designer_scenario_list", place, gateway => gateway.scenarios(place)],
  ["designer_flow_read", { ...place, flowId: "flow" }, gateway => gateway.flow({ ...place, flowId: "flow" })],
  ["designer_scenario_trace", scenarioPlace, gateway => gateway.trace(scenarioPlace)],
  ["designer_implementation_update_read", { ...place, updateId: "update" }, gateway => gateway.implementation({ ...place, updateId: "update" })],
  ["designer_scenario_work_item_list", scenarioPlace, gateway => gateway.workItems!.list(scenarioPlace)],
]

/** A server that records each call and answers a read with the valid result, with the storage it states when it states one. */
function recording(storage?: string) {
  const calls: { name: string; arguments?: Record<string, unknown> }[] = []
  const bridge: Parameters<typeof callDesigner>[0] = {
    async callServerTool(request) {
      calls.push(request)
      const result = valid[request.name as Tool] as Record<string, unknown>
      return { content: [], structuredContent: storage === undefined ? result : { ...result, storage } }
    },
  }
  return { calls, bridge }
}

test("every read of the models of the host names the connected storage and returns what the host answered", async () => {
  for (const [tool, args, read] of reads) {
    const { calls, bridge } = recording("connected")
    assert.deepEqual(await read(mcpConnectedDesignerGateway(bridge)), { ...valid[tool] as object, storage: "connected" }, tool)
    assert.deepEqual(calls, [{ name: tool, arguments: { ...args, storage: "connected" } }], tool)
  }
})

test("a read of the models on this PC names no storage", async () => {
  const { calls, bridge } = recording()
  const gateway = mcpDesignerGateway(bridge)
  await gateway.workspaces()
  await gateway.domains({ workspaceId: "workspace" })
  await gateway.scenarios(place)
  await gateway.flow({ ...place, flowId: "flow" })
  for (const { arguments: args } of calls) assert.equal(args && "storage" in args, false)
  assert.equal(calls.length, 4)
})

for (const storage of ["local", undefined]) {
  test(`an answer about the models of the host that ${storage ? "names this PC" : "names no storage"} is refused`, async () => {
    for (const [tool, , read] of reads) {
      await assert.rejects(read(mcpConnectedDesignerGateway(recording(storage).bridge)), error => {
        assert.ok(error instanceof GatewayError, tool)
        assert.equal(error.kind, "invalid-response", tool)
        assert.equal(error.message, "Designer returned a different storage.", tool)
        return true
      }, tool)
    }
  })
}

test("the models of the host cannot be changed from the view: every write is refused and nothing is sent", async () => {
  const { calls, bridge } = recording("connected")
  const gateway = mcpConnectedDesignerGateway(bridge)
  const write = { ...place, operationId: "operation" }
  const writes: [name: string, write: () => Promise<unknown>][] = [
    ["saveScenario", () => gateway.saveScenario({ ...write, id: "order", title: "Handle order", narrative, expectedVersion: 3 })],
    ["reorderScenarios", () => gateway.reorderScenarios({ ...write, section: "Intake", order: [{ id: "order", expectedVersion: 3 }] })],
    ["saveFlow", () => gateway.saveFlow({ ...write, id: "flow", name: "Order", parentFlowId: null, position: null, expectedVersion: 2, steps: [step] })],
    ["unlink", () => gateway.workItems!.unlink({ ...write, scenarioId: "order", referenceId: "reference" })],
  ]
  for (const [name, write] of writes) {
    await assert.rejects(write(), error => {
      assert.ok(error instanceof GatewayError, name)
      assert.equal(error.kind, "write-rejected", name)
      assert.equal(error.writeOutcome, "NotCommitted", name)
      assert.equal(error.message, "The models on the host cannot be changed here. Nothing was sent.", name)
      return true
    }, name)
  }
  assert.deepEqual(calls, [])
  assert.equal(gateway.workItems!.providers, undefined)
  assert.equal(gateway.workItems!.link, undefined)
})
