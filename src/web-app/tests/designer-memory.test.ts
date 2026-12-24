import assert from "node:assert/strict"
import { test } from "node:test"
import { GatewayError } from "@epic/web-features/errors"
import type { DesignerGateway } from "@epic/web-features/designer/gateway"
import { createDesignerMemory } from "@epic/web-features/designer/memory"
import { entriesProblem, scenarioProblem } from "../../web-features/designer/limits.ts"
import { saveStepDraft, stepDraft, stepDraftKey } from "@epic/web-features/designer/step-draft"
import { createScope } from "@epic/web-ui/scope"
import { mcpDesignerGateway } from "../src/features/designer/gateway.ts"
import type { ToolBridge } from "../src/tools/tool-client.ts"

const outage = () => new GatewayError("transport", "The reply was lost.")
const refusal = () => new GatewayError("write-rejected", "Sign in again.", { writeOutcome: "NotCommitted" })

async function opened(options?: Parameters<typeof createDesignerMemory>[0]) {
  const gateway = createDesignerMemory(options)
  const [{ id: workspaceId }] = (await gateway.workspaces!()).workspaces
  const [{ id: domainId }] = (await gateway.domains({ workspaceId })).domains
  const scope = { workspaceId, domainId }
  const { scenarios } = await gateway.scenarios(scope)
  return { gateway, scope, scenarios, accept: scenarios.find(({ id }) => id === "accept")! }
}

/** The held editor of the steps of a flow, as the page opens it. */
async function openSteps(options?: Parameters<typeof createDesignerMemory>[0]) {
  const { gateway, scope, accept } = await opened(options)
  const flowId = accept.processFlowId!
  const { flow, steps, directChildPositions } = await gateway.flow({ ...scope, flowId })
  const draft = createScope().drafts.open(stepDraftKey(scope, flowId), stepDraft)
  draft.set({ flow, childPositions: directChildPositions, steps: steps.filter(step => !step.retiredAtUtc) })
  const sent = () => gateway.calls.filter(call => call.operation === "saveFlow").map(call => call.request as { operationId: string })
  return { gateway, scope, draft, sent }
}

test("a Designer edit saves through any gateway, and an edit of an earlier version is refused", async () => {
  const { gateway, scope, accept } = await opened()
  const edit = { ...scope, id: accept.id, title: "Accept an order", narrative: accept.narrative, expectedVersion: accept.version }
  const saved = await gateway.saveScenario({ ...edit, operationId: "one" })
  assert.deepEqual([saved.title, saved.version], ["Accept an order", accept.version + 1])
  await assert.rejects(gateway.saveScenario({ ...edit, operationId: "two" }), { kind: "write-rejected", writeOutcome: "Rejected" })
})

test("an unchanged step edit whose reply was lost keeps its operation ID, and a refused repeat stays unknown", async () => {
  const { gateway, scope, draft, sent } = await openSteps()
  gateway.failNext("saveFlow", outage(), { applied: true })
  await saveStepDraft(gateway, scope, draft)
  assert.equal(draft.get()?.error, "The reply was lost.")
  gateway.failNext("saveFlow", refusal())
  await saveStepDraft(gateway, scope, draft)
  assert.equal(draft.get()?.error, "This attempt was not accepted, but an earlier one may have been saved. Sign in again.")
  assert.equal(draft.get()?.attempt?.uncertain, true)
  // This server keeps no operation ID, so the repeat meets the version that the first attempt made. That does not settle it either.
  await saveStepDraft(gateway, scope, draft)
  assert.match(draft.get()?.error ?? "", /an earlier one may have been saved\. The model changed/)
  assert.equal(new Set(sent().map(request => request.operationId)).size, 1)
})

test("another text after an unknown outcome is another operation, and its refusal still leaves the first one open", async () => {
  const { gateway, scope, draft, sent } = await openSteps()
  gateway.failNext("saveFlow", outage())
  await saveStepDraft(gateway, scope, draft)
  draft.set(current => current && { ...current, steps: current.steps.map(step => ({ ...step, label: "Quote again" })) })
  gateway.failNext("saveFlow", refusal())
  await saveStepDraft(gateway, scope, draft)
  assert.match(draft.get()?.error ?? "", /an earlier one may have been saved/)
  await saveStepDraft(gateway, scope, draft)
  assert.equal(draft.get()?.saved?.steps[0].label, "Quote again")
  const [first, second, third] = sent().map(request => request.operationId)
  assert.notEqual(second, first)
  assert.equal(third, second)
})

test("a step edit that was refused at once is settled: the next save is a new operation and its refusal is plain", async () => {
  const { gateway, scope, draft, sent } = await openSteps()
  for (const _ of [1, 2]) {
    gateway.failNext("saveFlow", refusal())
    await saveStepDraft(gateway, scope, draft)
    assert.equal(draft.get()?.error, "Sign in again.")
    assert.equal(draft.get()?.attempt?.uncertain, false)
  }
  const [first, second] = sent().map(request => request.operationId)
  assert.notEqual(second, first)
})

test("a server that keeps the operation ID confirms the repeat of a saved step edit", async () => {
  const { gateway, scope, draft } = await openSteps({ idempotentWrites: true })
  gateway.failNext("saveFlow", outage(), { applied: true })
  await saveStepDraft(gateway, scope, draft)
  await saveStepDraft(gateway, scope, draft)
  assert.equal(draft.get()?.error, undefined)
  assert.ok(draft.get()?.saved)
})

test("steps over the limit are not sent, and the editor names the field and keeps the text", async () => {
  const { gateway, scope, draft, sent } = await openSteps()
  const long = "x".repeat(100_001)
  draft.set(current => current && { ...current, steps: current.steps.map(step => ({ ...step, description: long })) })
  await saveStepDraft(gateway, scope, draft)
  assert.equal(draft.get()?.error, "Step 1 description has 100,001 characters, and at most 100,000 can be saved. Shorten it and save again.")
  assert.equal(draft.get()?.steps[0].description, long)
  assert.deepEqual(sent(), [])
  draft.set(current => current && { ...current, steps: current.steps.map(step => ({ ...step, description: ` ${"x".repeat(100_000)} ` })) })
  await saveStepDraft(gateway, scope, draft)
  assert.ok(draft.get()?.saved)
})

test("each text and each list of a scenario has the limit of the server, and the message names it", () => {
  const narrative = { businessPurpose: "p", startingFacts: { preconditions: [], assumptions: [] }, successfulOutcome: [], alternativeOutcomes: [],
    openQuestions: [], sourceSections: "", interaction: { participant: "p", trigger: "t", informationUsed: [], actions: [] } }
  const long = "x".repeat(100_001)
  assert.equal(scenarioProblem("x".repeat(500), narrative), undefined)
  assert.match(scenarioProblem("x".repeat(501), narrative) ?? "", /^Title has 501 characters, and at most 500 /)
  assert.match(scenarioProblem("t", { ...narrative, businessPurpose: long }) ?? "", /^Business purpose has 100,001 /)
  assert.match(scenarioProblem("t", { ...narrative, interaction: { ...narrative.interaction, participant: long } }) ?? "", /^Participant /)
  assert.match(scenarioProblem("t", { ...narrative, interaction: { ...narrative.interaction, trigger: long } }) ?? "", /^Trigger /)
  assert.match(scenarioProblem("t", { ...narrative, processDiagram: long }) ?? "", /^Process diagram /)
  const entries = Array.from({ length: 200 }, () => "fact")
  assert.equal(entriesProblem("Preconditions", "Precondition", [...entries, " "]), undefined)
  assert.equal(entriesProblem("Preconditions", "Precondition", [...entries, "one more"]),
    "Preconditions has 201 entries, and at most 200 can be saved. Remove some and save again.")
  assert.match(entriesProblem("Preconditions", "Precondition", ["", long]) ?? "", /^Precondition 2 has /)
})

test("the MCP adapter sends each Designer write as before: without an operation ID, and a new scenario without a version", async () => {
  const requests: { name: string; arguments?: Record<string, unknown> }[] = []
  const bridge: ToolBridge = { async callServerTool({ name, arguments: args }) {
    requests.push({ name, arguments: JSON.parse(JSON.stringify(args)) as Record<string, unknown> })
    throw new TypeError("offline")
  } }
  const gateway = mcpDesignerGateway(bridge)
  const { scope, accept } = await opened()
  const { title, narrative } = accept
  const operationId = "one"
  const address = { ...scope, scenarioId: "accept" }
  const flow = { ...scope, id: "flow", name: "Accept", parentFlowId: null, position: null, expectedVersion: 3, steps: [] }
  const order = { ...scope, section: "Intake", order: [{ id: "accept", expectedVersion: 1 }] }
  const sends: ((gateway: DesignerGateway) => Promise<unknown>)[] = [
    gateway => gateway.saveScenario({ ...scope, id: "new", title, narrative, expectedVersion: null, newProcessFlowId: "flow", operationId }),
    gateway => gateway.saveScenario({ ...scope, id: "accept", title, narrative, expectedVersion: 0, operationId }),
    gateway => gateway.reorderScenarios({ ...order, operationId }),
    gateway => gateway.saveFlow({ ...flow, operationId }),
    gateway => gateway.workItems!.link!({ ...address, providerConnectionId: "board", locator: "42", operationId }),
    gateway => gateway.workItems!.unlink({ ...address, referenceId: "reference", operationId }),
  ]
  for (const send of sends) await assert.rejects(send(gateway), /offline/)
  assert.deepEqual(requests, [
    { name: "designer_scenario_save", arguments: { request: { ...scope, id: "new", title, narrative, newProcessFlowId: "flow" } } },
    { name: "designer_scenario_save", arguments: { request: { ...scope, id: "accept", title, narrative, expectedVersion: 0 } } },
    { name: "designer_scenario_reorder", arguments: { request: order } },
    { name: "designer_flow_save", arguments: { request: flow } },
    { name: "designer_scenario_work_item_link", arguments: { ...address, providerConnectionId: "board", locator: "42" } },
    { name: "designer_scenario_work_item_unlink", arguments: { ...address, referenceId: "reference" } },
  ])
})
