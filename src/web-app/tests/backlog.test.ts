import assert from "node:assert/strict"
import { test } from "node:test"
import { readFileSync } from "node:fs"
import { backlogGateway, backlogParsers } from "../src/features/backlog/gateway.ts"
import { planningRows, countStatus, scopeChanges } from "../src/features/backlog/rows.ts"

function fixture() {
  const json = readFileSync(new URL("../../../tests/Payloads/backlog_read/connected.json", import.meta.url), "utf8")
  return backlogParsers.backlog_read(JSON.parse(json), "")
}

test("a shared requirement counts once while each gate reports only its own verification", () => {
  const { data } = fixture()
  data.plan.milestones.push({ ...data.plan.milestones[0], id: "m2" })
  data.plan.gates.push({ ...data.plan.gates[0], id: "g2", milestoneId: "m2" })
  data.progress.push({ gateId: "g2", target: "Requirement", targetId: "R1", implementation: "Implemented", verification: "Open" })
  const all = planningRows(data, "")
  assert.deepEqual(countStatus(all.requirement), [0, 1, 0])
  assert.deepEqual(all.gate.map(g => g.coverage), [["Verified"], ["Open"]])
  assert.deepEqual(countStatus(planningRows(data, "m1").requirement), [1, 0, 0])
  data.progress.at(-1)!.verification = "Stale"
  assert.deepEqual(countStatus(planningRows(data, "").requirement), [0, 0, 1])
})

test("scope comparison identifies added work, removed tests and revised terms independently", () => {
  const { data } = fixture()
  const scope = data.currentScope[0]
  scope.scope = scope.scope.filter(row => row.key !== "Test/t1")
  scope.scope[0].text = "Changed outcome"
  assert.deepEqual(scopeChanges(data, "m1", 0).map(c => [c.key, c.kind]), [
    ["Milestone/m1", "Changed"], ["Test/t1", "Removed"], ["Work/i1", "Added"],
  ])
})

test("the Backlog client refuses a response from a different storage, workspace or edit", async () => {
  const response = fixture()
  const workspaceId = response.data.workspaceId
  const gateway = backlogGateway({ async callServerTool({ name }) {
    return { content: [], structuredContent: name === "backlog_change" ?
      { ...response, data: { workspaceId, operationId: "other", revision: 1 } } : response }
  } }, "connected")
  const signal = new AbortController().signal
  await assert.rejects(gateway.read("other", signal), /different workspace/)
  await assert.rejects(gateway.save(workspaceId, { operationId: "expected", expectedVersion: "v", item: response.data.plan.items[0] }), /not confirmed/)
  response.storage = "local"
  await assert.rejects(gateway.read(workspaceId, signal), /different storage/)
})
