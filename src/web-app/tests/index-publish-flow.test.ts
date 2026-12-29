import assert from "node:assert/strict"
import { test } from "node:test"
import { ToolError } from "../src/tools/tool-client.ts"
import type { CompareRequest, IndexComparison, IndexTransfer } from "../src/features/index/local-copy/local-copy.ts"
import { createPublishFlow, publishNotice, type PublishFlow } from "../src/features/index/local-copy/publish-flow.ts"
import { answering, comparison, index, later, step, transfer } from "./index-local-copy-fixtures.ts"
import { changedPlan, lostAnswer, refusedWrite } from "./index-local-copy-refusal.ts"

const planned = (plan: string) => comparison({ plan, wouldSend: [step("dossier", "brief")] })

function publishing({ comparisons, results, request = index }: {
  comparisons: (IndexComparison | Error | Promise<IndexComparison>)[]
  results: (IndexTransfer | Error | Promise<IndexTransfer>)[]
  request?: CompareRequest
}) {
  const compare = answering<[CompareRequest, AbortSignal?], IndexComparison>(...comparisons)
  const publish = answering<[CompareRequest, string, boolean], IndexTransfer>(...results)
  const settled = { count: 0 }
  const flow = createPublishFlow({ compare: compare.answer, publish: publish.answer }, request, () => { settled.count++ })
  return { flow, compares: compare.calls, publishes: publish.calls, settled }
}

function reviewed(flow: PublishFlow) {
  const state = flow.getSnapshot()
  assert.equal(state.phase, "review")
  return state as Extract<typeof state, { phase: "review" }>
}

test("a publish shows its list first and sends nothing before the person confirms it", async () => {
  const result = transfer({ steps: [step("dossier", "brief")] })
  const { flow, publishes, settled } = publishing({ comparisons: [planned("plan-1")], results: [result] })

  await flow.start()
  assert.equal(reviewed(flow).comparison.plan, "plan-1")
  assert.deepEqual(publishes, [])
  assert.equal(settled.count, 0)

  await flow.publish()
  assert.deepEqual(publishes, [[index, "plan-1", false]])
  assert.deepEqual(flow.getSnapshot(), { phase: "done", result })
  assert.equal(settled.count, 1)
})

const asking = (question: string | null) => transfer({ complete: false, requiresConfirmation: true, question })

test("the question of the server waits for a yes of its own, and that yes sends the same plan", async () => {
  const result = transfer({ steps: [step("dossier", "brief")] })
  const { flow, publishes, settled } = publishing({ comparisons: [planned("plan-1")], results: [asking("Publish 1 dossier to the host?"), result] })
  await flow.start()
  // A yes before there is a question answers nothing.
  await flow.confirm()
  assert.deepEqual(publishes, [])

  await flow.publish()
  assert.deepEqual(flow.getSnapshot(), { phase: "asking", comparison: planned("plan-1"), question: "Publish 1 dossier to the host?", nothingSent: true })
  assert.deepEqual(publishes, [[index, "plan-1", false]])
  // Nothing was sent, so the page has nothing to compare again. Another click on Publish is no yes to the question either.
  await flow.publish()
  assert.deepEqual([publishes.length, settled.count], [1, 0])

  await flow.confirm()
  assert.deepEqual(publishes, [[index, "plan-1", false], [index, "plan-1", true]])
  assert.deepEqual(flow.getSnapshot(), { phase: "done", result })
})

test("a server that asks again gets no answer from the app, and one without a question sends nothing", async () => {
  const { flow, publishes } = publishing({ comparisons: [planned("plan-1")], results: [asking("First question?"), asking("Second question?"), asking(null)] })
  await flow.start()
  await flow.publish()
  await flow.confirm()
  assert.deepEqual(flow.getSnapshot(), { phase: "asking", comparison: planned("plan-1"), question: "Second question?", nothingSent: true })
  assert.equal(publishes.length, 2)

  await flow.confirm()
  assert.match(reviewed(flow).error ?? "", /Nothing was sent/)
})

test("a person who leaves the question unanswered sends nothing, also not with a click that still comes", async () => {
  const asked = publishing({ comparisons: [planned("plan-1")], results: [asking("Publish 1 dossier to the host?"), transfer()] })
  await asked.flow.start()
  await asked.flow.publish()
  assert.equal(asked.flow.cancel(), true)
  await asked.flow.confirm()
  assert.deepEqual(asked.publishes, [[index, "plan-1", false]])

  const listed = publishing({ comparisons: [planned("plan-1"), planned("plan-2")], results: [transfer()] })
  await listed.flow.start()
  assert.equal(listed.flow.cancel(), true)
  await listed.flow.publish()
  await listed.flow.start()
  assert.deepEqual([listed.publishes.length, listed.compares.length], [0, 1])
})

test("a plan that changed while the question was open brings the new list, which is asked about again", async () => {
  const { flow, publishes } = publishing({ comparisons: [planned("plan-1"), planned("plan-2")],
    results: [asking("Publish plan 1?"), changedPlan(), asking("Publish plan 2?")] })
  await flow.start()
  await flow.publish()
  await flow.confirm()
  assert.deepEqual([reviewed(flow).comparison.plan, reviewed(flow).replaced], ["plan-2", true])

  await flow.publish()
  assert.deepEqual(publishes, [[index, "plan-1", false], [index, "plan-1", true], [index, "plan-2", false]])
  assert.equal(flow.getSnapshot().phase, "asking")
})

test("a plan that no longer matches brings the new list, and only that list can be confirmed next", async () => {
  const result = transfer()
  const { flow, publishes, compares, settled } = publishing({
    comparisons: [planned("plan-1"), planned("plan-2")],
    results: [changedPlan(), result],
  })
  await flow.start()
  await flow.publish()

  const state = reviewed(flow)
  assert.equal(state.comparison.plan, "plan-2")
  assert.equal(state.replaced, true)
  assert.match(publishNotice(state) ?? "", /nothing was sent/)
  assert.deepEqual(publishes, [[index, "plan-1", false]])
  assert.equal(compares.length, 2)
  assert.equal(settled.count, 1)

  await flow.publish()
  assert.deepEqual(publishes, [[index, "plan-1", false], [index, "plan-2", false]])
})

test("a publish that was refused keeps its list and says why", async () => {
  const { flow, compares, settled } = publishing({ comparisons: [planned("plan-1")], results: [refusedWrite("The person said no.")] })
  await flow.start()
  await flow.publish()
  const state = reviewed(flow)
  assert.equal(state.error, "The person said no.")
  assert.equal(state.comparison.plan, "plan-1")
  assert.deepEqual([compares.length, settled.count], [1, 1])
})

test("a publish whose call fails in transit compares again and says that some of it may be on the host", async () => {
  const { flow, publishes, compares, settled } = publishing({ comparisons: [planned("plan-1"), planned("plan-2")], results: [lostAnswer()] })
  await flow.start()
  await flow.publish()

  const state = reviewed(flow)
  assert.deepEqual([state.comparison.plan, state.lost, state.error, state.nothingSent], ["plan-2", "The connection was lost.", undefined, false])
  assert.equal(publishNotice(state), "The answer to the last publish was lost, so some of it may be on the host. This is what differs now.")
  assert.deepEqual([publishes.length, compares.length, settled.count], [1, 2, 1])
})

test("only a refusal that rules out a write settles a publish", async () => {
  const failures = [new Error("Epic answered for a different index or dossier."),
    new ToolError("rejected", "index_local_copy_publish", "The outcome is unknown.", { code: "MOD102", writeOutcome: "Unknown" }),
    new ToolError("rejected", "index_local_copy_publish", "Refused.", { code: "MOD103", member: "plan" }),
    new ToolError("invalid-response", "index_local_copy_publish", "Unexpected data.")]
  for (const failure of failures) {
    const { flow } = publishing({ comparisons: [planned("plan-1"), planned("plan-2")], results: [failure] })
    await flow.start()
    await flow.publish()
    assert.deepEqual([reviewed(flow).comparison.plan, reviewed(flow).lost], ["plan-2", failure.message])
  }
  const kept = publishing({ comparisons: [planned("plan-1")], results: [new ToolError("write-rejected", "index_local_copy_publish", "Full.", { writeOutcome: "NotCommitted" })] })
  await kept.flow.start()
  await kept.flow.publish()
  assert.deepEqual([reviewed(kept.flow).error, reviewed(kept.flow).lost], ["Full.", undefined])
})

test("after a lost answer the dialog never says again that nothing was sent", async () => {
  const { flow } = publishing({
    comparisons: [planned("plan-1"), new Error("The host is not reachable."), planned("plan-2"), planned("plan-3")],
    results: [lostAnswer(), changedPlan(), asking(null), asking("Publish?"), refusedWrite("You may not write here."), transfer()],
  })
  const silent = () => {
    const state = flow.getSnapshot()
    assert.doesNotMatch([publishNotice(state), "error" in state ? state.error : ""].join(" "), /nothing was sent/i)
    assert.equal("nothingSent" in state && state.nothingSent, false)
    return state
  }
  await flow.start()
  await flow.publish()
  // The comparison that the flow started itself failed. The person tries it again.
  const failed = silent()
  assert.equal(failed.phase, "failed")
  assert.equal(publishNotice(failed), "The answer to the last publish was lost, so some of it may be on the host.")
  await flow.start()
  assert.match(publishNotice(silent()) ?? "", /^The answer to the last publish was lost/)

  // Refused over the plan, then asked without a question, then asked, then refused: the loss is told each time.
  await flow.publish()
  assert.deepEqual([reviewed(flow).comparison.plan, reviewed(flow).replaced], ["plan-3", true])
  assert.match(publishNotice(silent()) ?? "", /^The answer to the last publish was lost/)
  await flow.publish()
  assert.equal(silent().phase, "review")
  await flow.publish()
  assert.equal(silent().phase, "asking")
  await flow.confirm()
  assert.equal(reviewed(flow).error, "The next publish was refused. You may not write here.")
  silent()

  // An answer ends the loss. What was sent before it stays sent.
  await flow.publish()
  assert.equal(flow.getSnapshot().phase, "done")
})

test("a new list after a publish that was answered does not say that nothing was sent", async () => {
  const { flow } = publishing({ comparisons: [planned("plan-1"), planned("plan-2"), planned("plan-3")],
    results: [transfer({ complete: false, stopped: "The budget is spent." }), changedPlan()] })
  await flow.start()
  await flow.publish()
  await flow.start()
  assert.equal(publishNotice(reviewed(flow)), undefined)
  await flow.publish()
  assert.equal(publishNotice(reviewed(flow)), "Something changed after the last list was made. This is the new list.")
})

test("a denial of the host keeps the list and its message, also when it asks to compare again", async () => {
  const denied = refusedWrite("You may not write here. Compare again after your role changed.")
  const { flow, compares } = publishing({ comparisons: [planned("plan-1")], results: [denied] })
  await flow.start()
  await flow.publish()
  assert.equal(reviewed(flow).error, denied.message)
  assert.equal(compares.length, 1)
})

test("a publish that stopped shows what was sent, and the rest starts from a new comparison", async () => {
  const stopped = transfer({ complete: false, stopped: "The budget for writes to the host is spent.", steps: [step("document", "one"), step("dossier", "brief", "left", "The run stopped before it.")] })
  const { flow } = publishing({ comparisons: [planned("plan-1"), planned("plan-2")], results: [stopped] })
  await flow.start()
  await flow.publish()
  assert.deepEqual(flow.getSnapshot(), { phase: "done", result: stopped })

  await flow.start()
  assert.equal(reviewed(flow).comparison.plan, "plan-2")
  assert.equal(reviewed(flow).replaced, false)
})

test("a publish that the person cancels shows no list when the comparison still answers, and one that was sent tells what it did", async () => {
  const listing = later<IndexComparison>()
  const cancelled = publishing({ comparisons: [listing.promise], results: [] })
  const started = cancelled.flow.start()
  assert.equal(cancelled.flow.cancel(), true)
  assert.equal(cancelled.compares[0][1]?.aborted, true)
  listing.give(planned("plan-1"))
  await started
  assert.deepEqual(cancelled.flow.getSnapshot(), { phase: "comparing" })

  const answer = later<IndexTransfer>()
  const sent = publishing({ comparisons: [planned("plan-1")], results: [answer.promise] })
  await sent.flow.start()
  const sending = sent.flow.publish()
  assert.equal(sent.flow.cancel(), false)
  const result = transfer({ steps: [step("dossier", "brief")] })
  answer.give(result)
  await sending
  assert.deepEqual(sent.flow.getSnapshot(), { phase: "done", result })
  assert.equal(sent.settled.count, 1)
})

test("a list without a plan cannot be sent", async () => {
  const { flow, publishes } = publishing({ comparisons: [comparison({ wouldLeave: [step("dossier", "brief", "left", "Fetch first.")] })], results: [] })
  await flow.publish()
  await flow.start()
  await flow.publish()
  assert.deepEqual(publishes, [])
  assert.equal(flow.getSnapshot().phase, "review")
})

test("Publish mine compares the one dossier with that choice, and a failed comparison can start again", async () => {
  const request = { ...index, dossierId: "brief", publishMine: true }
  const { flow, compares } = publishing({ comparisons: [new Error("The host is not reachable."), planned("plan-1")], results: [], request })
  await flow.start()
  assert.deepEqual(flow.getSnapshot(), { phase: "failed", error: "The host is not reachable.", nothingSent: true })
  await flow.start()
  assert.deepEqual(compares.map(([asked]) => asked), [request, request])
  assert.equal(reviewed(flow).comparison.plan, "plan-1")
})
