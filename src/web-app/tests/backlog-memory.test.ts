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
