import assert from "node:assert/strict"
import { mock, test } from "node:test"
import { readFileSync } from "node:fs"
import { planningRows, countStatus, scopeChanges } from "@epic/web-features/backlog/rows"
import { saveMutation } from "@epic/web-features/backlog/save"
import { backlogParsers, mcpBacklogGateway } from "../src/features/backlog/gateway.ts"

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
  const gateway = mcpBacklogGateway({ async callServerTool({ name }) {
    return { content: [], structuredContent: name === "backlog_change" ?
      { ...response, data: { workspaceId, backlogId: workspaceId, operationId: "other", revision: 1 } } : response }
  } })
  const signal = new AbortController().signal
  await assert.rejects(gateway.read({ workspaceId: "other" }, { signal }), /different workspace/)
  await assert.rejects(saveMutation(gateway, workspaceId, { backlogId: workspaceId, operationId: "expected", expectedVersion: "v", item: response.data.plan.items[0] }), /not confirmed/)
  response.storage = "local"
  await assert.rejects(gateway.read({ workspaceId }, { signal }), /different storage/)
})

requirement("backlog-gateway", "a different backlog cannot confirm a read, change or review decision", async () => {
  const response = fixture()
  const { workspaceId } = response.data
  const meta = { backlogId: "second", operationId: "edit", expectedVersion: "v" }
  const gateway = mcpBacklogGateway({ async callServerTool({ name, arguments: args }) {
    const body = name === "backlog_read" ? args : name === "backlog_decide" ? args?.decision : args?.change
    assert.equal((body as { backlogId: string }).backlogId, "second")
    return { content: [], structuredContent: name === "backlog_read" ? response :
      { ...response, data: { workspaceId, backlogId: workspaceId, operationId: "edit", revision: 1 } } }
  } })
  await assert.rejects(gateway.read({ workspaceId, backlogId: "second" }), /different backlog/)
  await assert.rejects(saveMutation(gateway, workspaceId, { ...meta, renameBacklog: "App" }), /not confirmed/)
  await assert.rejects(saveMutation(gateway, workspaceId, { ...meta, decision: { milestoneId: "m", gateId: null,
    outcome: "Rejected", expectedScope: "scope", reason: "Unfinished" } }), /not confirmed/)
})

requirement("backlog-gateway", "a complete review joins versioned wording pages and a baseline split within a character", async () => {
  const response = fixture()
  const { workspaceId, backlogId, plan, requirements, currentScope } = response.data
  const baseline = { ...currentScope[0], name: "Reviewed 🌿" }
  const bytes = Buffer.from(JSON.stringify(baseline))
  const split = bytes.indexOf("🌿") + 1
  const summary = { ...response.data, requirements: [], currentScope: [], plan: { ...plan, baselines: [] } }
  const empty = { ...summary, backlogs: [], scenarios: [], progress: [], readiness: [],
    plan: { revision: plan.revision, milestones: [], gates: [], items: [], scenarios: [], tests: [], evidence: [], decisions: [], baselines: [] } }
  const page = { snapshot: "review", offset: 0, total: 4, fragment: null, next: "review.1.0" }
  const fragment = (offset: number, end?: number) => ({
    section: "baselines", offset, length: bytes.length, base64: bytes.subarray(offset, end).toString("base64"),
  })
  const pages = [
    { ...summary, page },
    { ...empty, requirements: [requirements[0]], page: { ...page, offset: 1, next: "review.2.0" } },
    { ...empty, page: { ...page, offset: 2, next: `review.2.${split}`, fragment: fragment(0, split) } },
    { ...empty, page: { ...page, offset: 2, next: "review.3.0", fragment: fragment(split) } },
    { ...empty, currentScope: [currentScope[0]], page: { ...page, offset: 3, next: null } },
  ]
  let index = 0
  let lifetime: AbortSignal | undefined
  const gateway = mcpBacklogGateway({ async callServerTool({ name, arguments: args }, options) {
    assert.ok(options?.signal)
    lifetime ??= options.signal
    assert.equal(options.signal, lifetime)
    assert.equal(name, "backlog_read")
    assert.equal(args?.cursor, pages[index - 1]?.page.next)
    return { content: [], structuredContent: { ...response, data: pages[index++] } }
  } })
  const result = await gateway.read({ workspaceId, backlogId })
  assert.equal(index, 5)
  assert.equal(result.version, response.data.version)
  assert.deepEqual(result.plan.baselines, [baseline])
  assert.deepEqual(result.requirements, [requirements[0]])
  assert.deepEqual(result.currentScope, [currentScope[0]])
  assert.equal(result.page, undefined)
})

requirement("backlog-gateway", "the original deadline interrupts a pending continuation", async () => {
  const response = fixture()
  const { data } = response
  const count = 1 + data.requirements.length + data.plan.baselines.length + data.currentScope.length
  const page = { snapshot: "review", offset: 0, total: count + 1, fragment: null, next: `review.${count}.0` }
  const deadline = new AbortController()
  const timeout = mock.method(AbortSignal, "timeout", (milliseconds: number) => {
    assert.equal(milliseconds, 100_000)
    return deadline.signal
  })
  let calls = 0
  try {
    const gateway = mcpBacklogGateway({ async callServerTool(_, options) {
      if (++calls === 2) {
        deadline.abort(new DOMException("Review expired", "TimeoutError"))
        options?.signal?.throwIfAborted()
        assert.fail("The continuation did not share the deadline")
      }
      return { content: [], structuredContent: { ...response, data: { ...data, page } } }
    } })
    await assert.rejects(gateway.read(data), { name: "TimeoutError" })
    assert.equal(calls, 2)
    assert.equal(timeout.mock.callCount(), 1)
  } finally {
    timeout.mock.restore()
  }
})

requirement("backlog-gateway", "an interrupted or inconsistent page sequence cannot replace the selected plan", async () => {
  const response = fixture()
  const { data } = response
  const count = 1 + data.requirements.length + data.plan.baselines.length + data.currentScope.length
  const page = { snapshot: "review", offset: 0, total: count + 1, fragment: null, next: `review.${count}.0` }
  for (const change of [{ page: undefined }, { page }, { version: "wrong" }, { page: { ...page, snapshot: "different" } },
    { page: { ...page, offset: count, next: "repeat" } }]) {
    let calls = 0
    const gateway = mcpBacklogGateway({ async callServerTool() {
      assert.ok(++calls <= 2)
      const row = calls === 1 ? { ...data, page } : { ...data, page: { ...page, offset: count, next: null }, ...change }
      return { content: [], structuredContent: { ...response, data: row } }
    } })
    await assert.rejects(gateway.read(data), /inconsistent pages/)
    assert.equal(calls, 2)
  }
  const controller = new AbortController()
  let calls = 0
  const gateway = mcpBacklogGateway({ async callServerTool() {
    calls++
    controller.abort()
    return { content: [], structuredContent: { ...response, data: { ...data, page } } }
  } })
  await assert.rejects(gateway.read(data, { signal: controller.signal }))
  assert.equal(calls, 1)
})

requirement("backlog-gateway", "a fragmented editing summary cannot silently overwrite a detail collection", async () => {
  const response = fixture()
  const { data } = response
  const editing = { ...data, currentScope: [], plan: { ...data.plan, baselines: [] } }
  const empty = { ...editing, requirements: [], backlogs: [], scenarios: [], progress: [], readiness: [],
    plan: { revision: data.plan.revision, milestones: [], gates: [], items: [], scenarios: [], tests: [], evidence: [], decisions: [], baselines: [] } }
  const gateway = mcpBacklogGateway({ async callServerTool() {
    const bytes = Buffer.from(JSON.stringify(editing))
    const fragment = { section: "edit", offset: 0, length: bytes.length, base64: bytes.toString("base64") }
    const page = { snapshot: "review", offset: 0, total: 1, fragment, next: null }
    return { content: [], structuredContent: { ...response, data: { ...empty, page } } }
  } })
  await assert.rejects(gateway.read(data), /inconsistent pages/)
  editing.requirements = []
  const result = await gateway.read(data)
  assert.deepEqual(result.plan, editing.plan)
})

requirement("backlog-gateway", "wording receipts match the submitted ID even when Unicode casing differs", async () => {
  const response = fixture()
  const { workspaceId } = response.data
  const edit = { backlogId: workspaceId, operationId: "edit", expectedVersion: "plan",
    requirement: { id: "straße", description: "Keep the address", expectedVersion: null } }
  const receipt = { workspaceId, operationId: edit.operationId, submittedId: edit.requirement.id,
    requirement: { id: "STRAßE", description: edit.requirement.description, descriptionVersion: "v1" } }
  let data = receipt
  const gateway = mcpBacklogGateway({ async callServerTool({ name, arguments: args }) {
    assert.equal(name, "backlog_requirement_save")
    assert.deepEqual(args, { storage: "connected", workspaceId, requirement: { ...edit.requirement, operationId: edit.operationId } })
    return { content: [], structuredContent: { ...response, data } }
  } })
  await saveMutation(gateway, workspaceId, edit)
  for (const mismatch of [{ workspaceId: "other" }, { operationId: "other" }, { submittedId: "STRASSE" }]) {
    data = { ...receipt, ...mismatch }
    await assert.rejects(saveMutation(gateway, workspaceId, edit), /not confirmed/)
  }
})

requirement("backlog-gateway", "a lost wording reply is reconciled without a second write", async () => {
  const response = fixture()
  const { workspaceId } = response.data
  const original = response.data.requirements[0]
  const edit = { backlogId: workspaceId, operationId: "edit", expectedVersion: "plan",
    requirement: { id: original.id, description: "Keep all rows", expectedVersion: original.descriptionVersion } }
  const calls: string[] = []
  const gateway = mcpBacklogGateway({ async callServerTool({ name, arguments: args }) {
    calls.push(name)
    if (name === "backlog_requirement_save") throw new Error("Lost reply")
    assert.deepEqual(args, { workspaceId, backlogId: workspaceId, storage: "connected" })
    return { content: [], structuredContent: response }
  } })
  response.data.requirements = [{ id: original.id, description: edit.requirement.description, descriptionVersion: "v2" }]
  await saveMutation(gateway, workspaceId, edit)
  assert.deepEqual(calls, ["backlog_requirement_save", "backlog_read"])
  response.data.workspaceId = "other"
  await assert.rejects(saveMutation(gateway, workspaceId, edit, true), /could not be checked/)
  response.data.workspaceId = workspaceId
  response.data.requirements[0].description = "Someone else's change"
  await assert.rejects(saveMutation(gateway, workspaceId, edit, true), /requirement changed/)
  assert.deepEqual(calls.slice(2), ["backlog_read", "backlog_read"])
  response.data.requirements = [original]
  await assert.rejects(saveMutation(gateway, workspaceId, edit, true), /Lost reply/)
  assert.deepEqual(calls.slice(-3), ["backlog_read", "backlog_requirement_save", "backlog_read"])
})
