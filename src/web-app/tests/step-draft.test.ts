import assert from "node:assert/strict"
import { test } from "node:test"
import { createScope } from "@epic/web-ui/scope"
import type { ToolBridge } from "../src/tools/tool-client.ts"
import type { FlowResult } from "@epic/web-features/designer/payloads"
import { saveStepDraft, stepDraft, stepDraftKey, type StepDraft } from "@epic/web-features/designer/step-draft"
import { mcpDesignerGateway } from "../src/features/designer/gateway.ts"

const pricing = { workspaceId: "zulu", domainId: "pricing" }
const opened: StepDraft = {
  flow: { id: "external-order", name: "External order", parentFlowId: null, position: null, structureVersion: 3 },
  childPositions: [0, 2],
  steps: [{ id: "step-1", label: "Read the order", description: "Read every line.", position: 1 }],
}
// What the server returns for a save of the opened steps.
const saved: FlowResult = {
  flow: { ...opened.flow, structureVersion: 4 },
  steps: opened.steps.map(step => ({ ...step, retiredAtUtc: null })),
  directChildPositions: [0, 2],
}

test("an open step editor is a draft before a step changes, and Cancel ends it", () => {
  const workspace = createScope()
  const draft = workspace.drafts.open(stepDraftKey(pricing, "external-order"), stepDraft)
  assert.equal(draft.get(), null)
  assert.deepEqual(workspace.drafts.dirty(), [])

  draft.set(opened)
  assert.deepEqual(workspace.drafts.dirty(), [{ key: "designer.steps:pricing:external-order", label: "Designer" }])

  draft.clear()
  assert.equal(draft.get(), null)
  assert.deepEqual(workspace.drafts.dirty(), [])
})

test("typed steps keep the flow version and the child positions the editor was opened against", () => {
  const workspace = createScope()
  const draft = workspace.drafts.open(stepDraftKey(pricing, "external-order"), stepDraft)
  draft.set(opened)

  draft.set(current => current && { ...current, steps: [...current.steps, { id: "step-2", label: "Check the terms", description: "", position: 3 }] })

  const held = workspace.drafts.open(stepDraftKey(pricing, "external-order"), stepDraft).get()
  assert.equal(held?.flow.structureVersion, 3)
  assert.deepEqual(held?.childPositions, [0, 2])
  assert.deepEqual(held?.steps.map(step => step.label), ["Read the order", "Check the terms"])
})

test("each flow of each context has its own step draft, and a workspace change discards them all", () => {
  const launch = createScope()
  const workspace = createScope(launch)
  const order = workspace.drafts.open(stepDraftKey(pricing, "external-order"), stepDraft)
  const signing = workspace.drafts.open(stepDraftKey(pricing, "signing"), stepDraft)
  const other = workspace.drafts.open(stepDraftKey({ ...pricing, domainId: "billing" }, "external-order"), stepDraft)
  order.set(opened)
  assert.equal(signing.get(), null)
  assert.equal(other.get(), null)
  other.set(opened)

  workspace.end()

  assert.equal(order.get(), null)
  assert.equal(other.get(), null)
  assert.deepEqual(workspace.drafts.dirty(), [])
})

test("one rule says whether the editor is open: a held null and an answered save are no draft", () => {
  const workspace = createScope()
  const draft = workspace.drafts.open(stepDraftKey(pricing, "external-order"), stepDraft)

  draft.set(null)
  assert.equal(draft.dirty(), false)
  assert.deepEqual(workspace.drafts.dirty(), [])

  draft.set({ ...opened, saved })
  assert.equal(draft.dirty(), false)
  assert.deepEqual(workspace.drafts.dirty(), [])
})

type Answer = Awaited<ReturnType<ToolBridge["callServerTool"]>>

/** A host that answers a save when the test says so. */
function slowHost() {
  const requests: unknown[] = []
  const answers: ((answer: Answer) => void)[] = []
  const bridge: ToolBridge = {
    callServerTool(request) {
      requests.push(request)
      return new Promise<Answer>(resolve => answers.push(resolve))
    },
  }
  return { gateway: mcpDesignerGateway(bridge), requests, answer: (answer: Answer) => answers.shift()?.(answer) }
}

test("a save is on its way in the draft until it answers, and the answer stays with the draft", async () => {
  const workspace = createScope()
  const draft = workspace.drafts.open(stepDraftKey(pricing, "external-order"), stepDraft)
  draft.set({ ...opened, error: "An earlier save failed." })
  const host = slowHost()

  const save = saveStepDraft(host.gateway, pricing, draft)

  assert.equal(draft.get()?.saving, true)
  assert.equal(draft.get()?.error, undefined)
  assert.equal(draft.dirty(), true, "a workspace change still asks while the save is on its way")
  assert.deepEqual(host.requests, [{ name: "designer_flow_save", arguments: { request: {
    workspaceId: "zulu", domainId: "pricing", id: "external-order", name: "External order", parentFlowId: null, position: null,
    expectedVersion: 3, steps: opened.steps,
  } } }])

  await saveStepDraft(host.gateway, pricing, draft)
  assert.equal(host.requests.length, 1, "a draft with a save on its way sends nothing more")

  // Another page than the sender reads the same draft. It sees the save, and then its answer.
  const remounted = workspace.drafts.open(stepDraftKey(pricing, "external-order"), stepDraft)
  assert.equal(remounted.get()?.saving, true)
  host.answer({ content: [], structuredContent: saved })
  await save

  assert.deepEqual(remounted.get()?.saved, saved)
  assert.equal(remounted.get()?.saving, false)
  assert.equal(remounted.dirty(), false)
  assert.deepEqual(workspace.drafts.dirty(), [])
})

test("a failed save keeps the draft with its text and says why, and the next save sends again", async () => {
  const workspace = createScope()
  const draft = workspace.drafts.open(stepDraftKey(pricing, "external-order"), stepDraft)
  draft.set(opened)
  const host = slowHost()

  const save = saveStepDraft(host.gateway, pricing, draft)
  host.answer({ isError: true, content: [{ type: "text", text: "The model changed. Reload it before editing." }] })
  await save

  assert.equal(draft.get()?.error, "The model changed. Reload it before editing.")
  assert.equal(draft.get()?.saving, false)
  assert.deepEqual(draft.get()?.steps, opened.steps)
  assert.deepEqual(workspace.drafts.dirty(), [{ key: "designer.steps:pricing:external-order", label: "Designer" }])

  const again = saveStepDraft(host.gateway, pricing, draft)
  assert.equal(host.requests.length, 2)
  assert.equal(draft.get()?.error, undefined)
  host.answer({ content: [], structuredContent: saved })
  await again
  assert.deepEqual(draft.get()?.saved, saved)
})

test("an answer for a draft that no longer holds the save changes nothing", async () => {
  const workspace = createScope()
  const draft = workspace.drafts.open(stepDraftKey(pricing, "external-order"), stepDraft)
  draft.set(opened)
  const host = slowHost()

  // The draft was ended and opened again while the save was on its way.
  const replaced = saveStepDraft(host.gateway, pricing, draft)
  draft.clear()
  draft.set(opened)
  host.answer({ content: [], structuredContent: saved })
  await replaced
  assert.equal(draft.get(), opened)

  // The workspace changed while the save was on its way.
  const ended = saveStepDraft(host.gateway, pricing, draft)
  workspace.end()
  host.answer({ content: [], structuredContent: saved })
  await ended
  assert.equal(draft.get(), null)
  assert.deepEqual(workspace.drafts.dirty(), [])

  await saveStepDraft(host.gateway, pricing, draft)
  assert.equal(host.requests.length, 2, "nothing is sent for a draft that is not open")
})
