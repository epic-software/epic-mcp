import assert from "node:assert/strict"
import { test } from "node:test"
import { GatewayError } from "@epic/web-features/errors"
import { createBacklogMemory } from "@epic/web-features/backlog/memory"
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

test("@requirement:backlog-gateway a new plan answers under the ID of its operation", async () => {
  const { gateway, workspaceId, view } = await opened()
  await saveMutation(gateway, workspaceId, { backlogId: view.backlogId, operationId: "new-plan", expectedVersion: view.version, createBacklog: "Web" })
  const created = await gateway.read({ workspaceId, backlogId: "new-plan" })
  assert.deepEqual(created.backlogs.at(-1), { id: "new-plan", name: "Web" })
  assert.deepEqual(created.plan.items, [])
})
