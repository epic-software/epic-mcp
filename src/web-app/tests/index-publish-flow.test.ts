import assert from "node:assert/strict"
import { test } from "node:test"
import { ToolError } from "@epic/web-ui/tools"
import type { CompareRequest, IndexComparison, IndexTransfer } from "../src/features/index/local-copy/local-copy.ts"
import { createPublishFlow, type PublishFlow } from "../src/features/index/local-copy/publish-flow.ts"
import { answering, comparison, index, later, step, transfer } from "./index-local-copy-fixtures.ts"
import { refusal } from "./index-local-copy-refusal.ts"

const planned = (plan: string) => comparison({ plan, wouldSend: [step("dossier", "brief")] })

function publishing({ comparisons, results, request = index }: {
  comparisons: (IndexComparison | Error | Promise<IndexComparison>)[]
  results: (IndexTransfer | Error | Promise<IndexTransfer>)[]
  request?: CompareRequest
}) {
  const compare = answering<[CompareRequest, AbortSignal?], IndexComparison>(...comparisons)
  const publish = answering<[string, boolean?], IndexTransfer>(...results)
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
  assert.deepEqual(publishes, [["plan-1"]])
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
  assert.deepEqual(flow.getSnapshot(), { phase: "asking", comparison: planned("plan-1"), question: "Publish 1 dossier to the host?" })
  assert.deepEqual(publishes, [["plan-1"]])
  // Nothing was sent, so the page has nothing to compare again. Another click on Publish is no yes to the question either.
  await flow.publish()
  assert.deepEqual([publishes.length, settled.count], [1, 0])

  await flow.confirm()
  assert.deepEqual(publishes, [["plan-1"], ["plan-1", true]])
  assert.deepEqual(flow.getSnapshot(), { phase: "done", result })
})

test("a server that asks again gets no answer from the app, and one without a question sends nothing", async () => {
  const { flow, publishes } = publishing({ comparisons: [planned("plan-1")], results: [asking("First question?"), asking("Second question?"), asking(null)] })
  await flow.start()
  await flow.publish()
  await flow.confirm()
  assert.deepEqual(flow.getSnapshot(), { phase: "asking", comparison: planned("plan-1"), question: "Second question?" })
  assert.equal(publishes.length, 2)

  await flow.confirm()
  assert.match(reviewed(flow).error ?? "", /Nothing was sent/)
})

test("a person who leaves the question unanswered sends nothing", async () => {
  const { flow, publishes } = publishing({ comparisons: [planned("plan-1")], results: [asking("Publish 1 dossier to the host?")] })
  await flow.start()
  await flow.publish()
  assert.equal(flow.cancel(), true)
  assert.deepEqual(publishes, [["plan-1"]])
})

test("a plan that changed while the question was open brings the new list, which is asked about again", async () => {
  const { flow, publishes } = publishing({ comparisons: [planned("plan-1"), planned("plan-2")],
    results: [asking("Publish plan 1?"), refusal("plan"), asking("Publish plan 2?")] })
  await flow.start()
  await flow.publish()
  await flow.confirm()
  assert.deepEqual([reviewed(flow).comparison.plan, reviewed(flow).replaced], ["plan-2", true])

  await flow.publish()
  assert.deepEqual(publishes, [["plan-1"], ["plan-1", true], ["plan-2"]])
  assert.equal(flow.getSnapshot().phase, "asking")
})

test("a plan that no longer matches brings the new list, and only that list can be confirmed next", async () => {
  const result = transfer()
  const { flow, publishes, compares, settled } = publishing({
    comparisons: [planned("plan-1"), planned("plan-2")],
    results: [refusal("plan", "The two places changed since the comparison."), result],
  })
  await flow.start()
  await flow.publish()

  const state = reviewed(flow)
  assert.equal(state.comparison.plan, "plan-2")
  assert.equal(state.replaced, true)
  assert.deepEqual(publishes, [["plan-1"]])
  assert.equal(compares.length, 2)
  assert.equal(settled.count, 1)

  await flow.publish()
  assert.deepEqual(publishes, [["plan-1"], ["plan-2"]])
})

test("a publish that was refused keeps its list and says why", async () => {
  const { flow, settled } = publishing({ comparisons: [planned("plan-1")], results: [new Error("The person said no.")] })
  await flow.start()
  await flow.publish()
  const state = reviewed(flow)
  assert.equal(state.error, "The person said no.")
  assert.equal(state.comparison.plan, "plan-1")
  // A lost answer may still have sent something, so the page compares after a failure too.
  assert.equal(settled.count, 1)
})

test("a denial of the host keeps the list and its message, also when it asks to compare again", async () => {
  const denied = new ToolError("write-rejected", "index_local_copy_publish", "You may not write here. Compare again after your role changed.",
    { code: "MOD106", writeOutcome: "Rejected" })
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
  assert.deepEqual(flow.getSnapshot(), { phase: "failed", error: "The host is not reachable." })
  await flow.start()
  assert.deepEqual(compares.map(([asked]) => asked), [request, request])
  assert.equal(reviewed(flow).comparison.plan, "plan-1")
})
