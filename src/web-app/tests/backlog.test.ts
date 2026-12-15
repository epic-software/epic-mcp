import assert from "node:assert/strict"
import { test } from "node:test"
import { readFileSync } from "node:fs"
import { backlogGateway, backlogParsers } from "../src/features/backlog/gateway.ts"
import { planningRows, countStatus, scopeChanges } from "../src/features/backlog/rows.ts"

const covered = new Set<string>()

function requirement(id: string, name: string, check: () => void | Promise<void>) {
  covered.add(id)
  test(`@requirement:${id} ${name}`, check)
}

test("the web suite covers every assigned Backlog requirement", () => {
  const catalog = new URL("../../../tests/Epic.ContractTests/Requirements/backlog-acceptance.json", import.meta.url)
  const { requirements } = JSON.parse(readFileSync(catalog, "utf8")) as { requirements: Record<string, { suite: string }> }
  assert.deepEqual([...covered].sort(), Object.keys(requirements).filter(id => requirements[id].suite === "web").sort())
})

function fixture() {
  const json = readFileSync(new URL("../../../tests/Payloads/backlog_read/connected.json", import.meta.url), "utf8")
  return backlogParsers.backlog_read(JSON.parse(json), "")
}

requirement("backlog-summary", "a shared requirement counts once while each gate reports only its own verification", () => {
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

requirement("backlog-summary", "the chart excludes wording that belongs only to another plan", () => {
  const { data } = fixture()
  data.requirements.push({ id: "R2", description: "Mobile sign-in", descriptionVersion: "v1" })
  const rows = planningRows(data, "")
  assert.deepEqual(rows.requirement.map(r => r.id), ["R1"])
  assert.deepEqual(rows.workspaceRequirements.map(r => r.id), ["R1", "R2"])
  data.plan.items[0].requirementIds = ["R2"]
  assert.deepEqual(planningRows(data, "").requirement.map(r => r.id), ["R1", "R2"])
})

requirement("backlog-summary", "scope comparison identifies added work, removed tests and revised terms independently", () => {
  const { data } = fixture()
  const scope = data.currentScope[0]
  scope.scope = scope.scope.filter(row => row.key !== "Test/t1")
  scope.scope[0].text = "Changed outcome"
  assert.deepEqual(scopeChanges(data, "m1", 0).map(c => [c.key, c.kind]), [
    ["Milestone/m1", "Changed"], ["Test/t1", "Removed"], ["Work/i1", "Added"],
  ])
})

requirement("backlog-gateway", "the Backlog client refuses a response from a different storage, workspace or edit", async () => {
  const response = fixture()
  const workspaceId = response.data.workspaceId
  const gateway = backlogGateway({ async callServerTool({ name }) {
    return { content: [], structuredContent: name === "backlog_change" ?
      { ...response, data: { workspaceId, backlogId: workspaceId, operationId: "other", revision: 1 } } : response }
  } }, "connected")
  const signal = new AbortController().signal
  await assert.rejects(gateway.read("other", signal), /different workspace/)
  await assert.rejects(gateway.save(workspaceId, { backlogId: workspaceId, operationId: "expected", expectedVersion: "v", item: response.data.plan.items[0] }), /not confirmed/)
  response.storage = "local"
  await assert.rejects(gateway.read(workspaceId, signal), /different storage/)
})

requirement("backlog-gateway", "a different backlog cannot confirm a read, change or review decision", async () => {
  const response = fixture()
  const { workspaceId } = response.data
  const meta = { backlogId: "second", operationId: "edit", expectedVersion: "v" }
  const gateway = backlogGateway({ async callServerTool({ name, arguments: args }) {
    const body = name === "backlog_read" ? args : name === "backlog_decide" ? args?.decision : args?.change
    assert.equal((body as { backlogId: string }).backlogId, "second")
    return { content: [], structuredContent: name === "backlog_read" ? response :
      { ...response, data: { workspaceId, backlogId: workspaceId, operationId: "edit", revision: 1 } } }
  } }, "connected")
  await assert.rejects(gateway.read(workspaceId, undefined, "second"), /different backlog/)
  await assert.rejects(gateway.save(workspaceId, { ...meta, renameBacklog: "App" }), /not confirmed/)
  await assert.rejects(gateway.save(workspaceId, { ...meta, decision: { milestoneId: "m", gateId: null,
    outcome: "Rejected", expectedScope: "scope", reason: "Unfinished" } }), /not confirmed/)
})

requirement("backlog-gateway", "wording receipts match the submitted ID even when Unicode casing differs", async () => {
  const response = fixture()
  const { workspaceId } = response.data
  const edit = { backlogId: workspaceId, operationId: "edit", expectedVersion: "plan",
    requirement: { id: "straße", description: "Keep the address", expectedVersion: null } }
  const receipt = { workspaceId, operationId: edit.operationId, submittedId: edit.requirement.id,
    requirement: { id: "STRAßE", description: edit.requirement.description, descriptionVersion: "v1" } }
  let data = receipt
  const gateway = backlogGateway({ async callServerTool({ name, arguments: args }) {
    assert.equal(name, "backlog_requirement_save")
    assert.deepEqual(args, { storage: "connected", workspaceId, requirement: { ...edit.requirement, operationId: edit.operationId } })
    return { content: [], structuredContent: { ...response, data } }
  } }, "connected")
  await gateway.save(workspaceId, edit)
  for (const mismatch of [{ workspaceId: "other" }, { operationId: "other" }, { submittedId: "STRASSE" }]) {
    data = { ...receipt, ...mismatch }
    await assert.rejects(gateway.save(workspaceId, edit), /not confirmed/)
  }
})

requirement("backlog-gateway", "a lost wording reply is reconciled without a second write", async () => {
  const response = fixture()
  const { workspaceId } = response.data
  const original = response.data.requirements[0]
  const edit = { backlogId: workspaceId, operationId: "edit", expectedVersion: "plan",
    requirement: { id: original.id, description: "Keep all rows", expectedVersion: original.descriptionVersion } }
  const calls: string[] = []
  const gateway = backlogGateway({ async callServerTool({ name, arguments: args }) {
    calls.push(name)
    if (name === "backlog_requirement_save") throw new Error("Lost reply")
    assert.deepEqual(args, { workspaceId, backlogId: workspaceId, storage: "connected" })
    return { content: [], structuredContent: response }
  } }, "connected")
  response.data.requirements = [{ id: original.id, description: edit.requirement.description, descriptionVersion: "v2" }]
  await gateway.save(workspaceId, edit)
  assert.deepEqual(calls, ["backlog_requirement_save", "backlog_read"])
  response.data.workspaceId = "other"
  await assert.rejects(gateway.save(workspaceId, edit, true), /could not be checked/)
  response.data.workspaceId = workspaceId
  response.data.requirements[0].description = "Someone else's change"
  await assert.rejects(gateway.save(workspaceId, edit, true), /requirement changed/)
  assert.deepEqual(calls.slice(2), ["backlog_read", "backlog_read"])
  response.data.requirements = [original]
  await assert.rejects(gateway.save(workspaceId, edit, true), /Lost reply/)
  assert.deepEqual(calls.slice(-3), ["backlog_read", "backlog_requirement_save", "backlog_read"])
})
