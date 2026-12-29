import assert from "node:assert/strict"
import { test } from "node:test"
import { GatewayError } from "@epic/web-features/errors"
import { createBacklogMemory } from "@epic/web-features/backlog/memory"
import { refused, type Mutation, type View } from "@epic/web-features/backlog/payloads"
import { saveMutation } from "@epic/web-features/backlog/save"

const outage = () => new GatewayError("transport", "The reply was lost.")

async function opened() {
  const gateway = createBacklogMemory()
  const { workspaces: [{ id: workspaceId }] } = await gateway.catalog()
  return { gateway, workspaceId, view: await gateway.read({ workspaceId }) }
}

test("@requirement:backlog-gateway an edit saves through any gateway and a stale edit is refused", async () => {
  const { gateway, workspaceId, view } = await opened()
  const edit = { backlogId: view.backlogId, operationId: "one", expectedVersion: view.version, item: { ...view.plan.items[0], title: "Changed" } }
  await saveMutation(gateway, workspaceId, edit)
  assert.equal((await gateway.read({ workspaceId })).plan.items[0].title, "Changed")
  await assert.rejects(saveMutation(gateway, workspaceId, { ...edit, operationId: "two" }), { kind: "write-rejected", writeOutcome: "Rejected" })
})

test("@requirement:backlog-gateway a lost wording reply is settled by reading, over any gateway", async () => {
  for (const applied of [true, false]) {
    const { gateway, workspaceId, view } = await opened()
    const [{ id, descriptionVersion }] = view.requirements
    gateway.failNext("saveRequirement", outage(), { applied })
    const save = saveMutation(gateway, workspaceId, { backlogId: view.backlogId, operationId: "one", expectedVersion: view.version,
      requirement: { id, description: "Keep all rows", expectedVersion: descriptionVersion } })
    if (applied) await save
    else await assert.rejects(save, /reply was lost/)
    assert.deepEqual(gateway.calls.slice(-2).map(call => call.operation), ["saveRequirement", "read"])
  }
})

const writes: Record<string, { operation: "change" | "decide" | "saveRequirement"; edit: (view: View) => Mutation; count: (view: View) => number }> = {
  "plan change": { operation: "change", edit: view => ({ ...meta(view), evidence: { ...view.plan.evidence[0].observation, id: "new" } }),
    count: view => view.plan.evidence.filter(({ observation }) => observation.id === "new").length },
  decision: { operation: "decide", edit: view => ({ ...meta(view), decision: { milestoneId: "m1", gateId: "g1", outcome: "Rejected", reason: "Asked twice",
    expectedScope: "scope" } }), count: view => view.plan.decisions.filter(({ reason }) => reason === "Asked twice").length },
  "new requirement": { operation: "saveRequirement", edit: view => ({ ...meta(view), requirement: { id: "R9", description: "Keep the date", expectedVersion: null } }),
    count: view => view.requirements.filter(({ id }) => id === "R9").length },
}
const meta = (view: View) => ({ backlogId: view.backlogId, operationId: "one", expectedVersion: view.version })

for (const [name, { operation, edit, count }] of Object.entries(writes)) for (const writeOutcome of ["NotCommitted", "Rejected"] as const)
  test(`@requirement:backlog-gateway a ${name} whose reply was lost stays unknown when its repeat is ${writeOutcome}, until a receipt`, async () => {
    const { gateway, workspaceId, view } = await opened()
    const request = edit(view)
    gateway.failNext(operation, outage(), { applied: true })
    await assert.rejects(saveMutation(gateway, workspaceId, request), failure => !refused(failure))
    for (let repeat = 0; repeat < 2; repeat++) {
      gateway.failNext(operation, new GatewayError("write-rejected", "Try later.", { writeOutcome, code: "MOD101" }))
      await assert.rejects(saveMutation(gateway, workspaceId, request, true), (failure: GatewayError) => {
        assert.equal(refused(failure), false)
        assert.deepEqual([failure.kind, failure.writeOutcome, failure.code], ["rejected", "Unknown", "MOD101"])
        assert.match(failure.message, /^This attempt was not accepted, but an earlier one may have been saved\. Try later\.$/)
        return true
      })
    }
    await saveMutation(gateway, workspaceId, request, true)
    assert.equal(count(await gateway.read({ workspaceId })), 1)
    // A first attempt that is refused is settled at once.
    gateway.failNext(operation, new GatewayError("write-rejected", "Try later.", { writeOutcome }))
    await assert.rejects(saveMutation(gateway, workspaceId, { ...request, operationId: "two" }), failure => refused(failure))
  })

for (const idempotentRequirementSave of [false, true])
  test(`@requirement:backlog-gateway an uncertain wording edit is ${idempotentRequirementSave ? "sent again before the wording is read" : "read before it is sent again"}`, async () => {
    const saves = (gateway: ReturnType<typeof createBacklogMemory>, from: number) => gateway.calls.slice(from).map(call => call.operation)
    async function uncertain(applied: boolean) {
      const gateway = createBacklogMemory({ idempotentRequirementSave })
      const { workspaces: [{ id: workspaceId }] } = await gateway.catalog()
      const view = await gateway.read({ workspaceId })
      const [{ id, descriptionVersion }] = view.requirements
      const edit = { ...meta(view), requirement: { id, description: "Keep all rows", expectedVersion: descriptionVersion } }
      gateway.failNext("saveRequirement", outage(), { applied })
      gateway.failNext("read", outage())
      await assert.rejects(saveMutation(gateway, workspaceId, edit), /could not be checked/)
      const wording = async () => (await gateway.read({ workspaceId })).requirements.find(row => row.id === id)!
      return { gateway, workspaceId, edit, wording, from: gateway.calls.length }
    }

    // The first attempt was saved: its receipt or its wording confirms it, and nothing is written twice.
    const saved = await uncertain(true)
    const before = await saved.wording()
    await saveMutation(saved.gateway, saved.workspaceId, saved.edit, true)
    assert.deepEqual(saves(saved.gateway, saved.from + 1), [idempotentRequirementSave ? "saveRequirement" : "read"])
    assert.deepEqual(await saved.wording(), before)

    // It was not saved: the repeat saves it, under the same operation ID and with the same body.
    const lost = await uncertain(false)
    await saveMutation(lost.gateway, lost.workspaceId, lost.edit, true)
    assert.deepEqual(saves(lost.gateway, lost.from), idempotentRequirementSave ? ["saveRequirement"] : ["read", "saveRequirement"])
    const sent = lost.gateway.calls.filter(call => call.operation === "saveRequirement").map(call => call.request)
    assert.deepEqual(sent, [sent[0], sent[0]])
    assert.equal((await lost.wording()).description, "Keep all rows")

    // It was saved and somebody edited the wording since. Only the receipt of the operation can still confirm it.
    const passed = await uncertain(true)
    const { id, descriptionVersion } = await passed.wording()
    await passed.gateway.saveRequirement({ workspaceId: passed.workspaceId,
      requirement: { id, description: "Keep most rows", expectedVersion: descriptionVersion, operationId: "other" } })
    const repeat = saveMutation(passed.gateway, passed.workspaceId, passed.edit, true)
    if (idempotentRequirementSave) await repeat
    else await assert.rejects(repeat, failure => !refused(failure) && /requirement changed/.test((failure as Error).message))
    assert.equal((await passed.wording()).description, "Keep most rows")

    // A refused repeat is read back: the wording settles a first attempt that was saved, and leaves any other one unknown.
    for (const applied of [true, false]) {
      const denied = await uncertain(applied)
      if (applied && !idempotentRequirementSave) continue
      denied.gateway.failNext("saveRequirement", new GatewayError("write-rejected", "Try later.", { writeOutcome: "NotCommitted" }))
      const again = saveMutation(denied.gateway, denied.workspaceId, denied.edit, true)
      if (applied) await again
      else await assert.rejects(again, failure => !refused(failure) && /not accepted.*Try later/.test((failure as Error).message))
      assert.deepEqual(saves(denied.gateway, denied.from).slice(-2), ["saveRequirement", "read"])
    }
  })

test("@requirement:backlog-gateway an operation ID answers its own edit once and refuses another one", async () => {
  const { gateway, workspaceId, view } = await opened()
  const change = { ...meta(view), renameBacklog: "First" }
  const receipt = await gateway.change({ workspaceId, change })
  assert.deepEqual(await gateway.change({ workspaceId, change }), receipt)
  await assert.rejects(gateway.change({ workspaceId, change: { ...change, renameBacklog: "Second" } }), { writeOutcome: "Rejected" })
})

test("@requirement:backlog-gateway a new plan answers under the ID of its operation", async () => {
  const { gateway, workspaceId, view } = await opened()
  await saveMutation(gateway, workspaceId, { backlogId: view.backlogId, operationId: "new-plan", expectedVersion: view.version, createBacklog: "Web" })
  const created = await gateway.read({ workspaceId, backlogId: "new-plan" })
  assert.deepEqual(created.backlogs.at(-1), { id: "new-plan", name: "Web" })
  assert.deepEqual(created.plan.items, [])
})
