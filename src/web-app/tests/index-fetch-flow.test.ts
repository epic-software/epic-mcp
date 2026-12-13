import assert from "node:assert/strict"
import { test } from "node:test"
import { createArrivals } from "../src/features/index/local-copy/arrivals.ts"
import { createFetchFlow } from "../src/features/index/local-copy/fetch-flow.ts"
import type { CompareRequest, FetchRequest, IndexComparison, IndexTransfer } from "../src/features/index/local-copy/local-copy.ts"
import { answering, comparison, index, later, step, transfer } from "./index-local-copy-fixtures.ts"

function fetching({ comparisons = [], results = [], request = index, joins }: {
  comparisons?: (IndexComparison | Error | Promise<IndexComparison>)[]
  results?: (IndexTransfer | Error | Promise<IndexTransfer>)[]
  request?: FetchRequest
  joins?: (string | Error | Promise<string>)[]
}) {
  const compare = answering<[CompareRequest, AbortSignal?], IndexComparison>(...comparisons)
  const fetch = answering<[FetchRequest], IndexTransfer>(...results)
  const join = joins && answering<[], string>(...joins)
  const fetched: { result: IndexTransfer; holdsIndex: boolean }[] = []
  const flow = createFetchFlow({ tools: { compare: compare.answer, fetch: fetch.answer }, request, join: join?.answer, onFetched: (result, holdsIndex) => { fetched.push({ result, holdsIndex }) } })
  return { flow, compares: compare.calls, fetches: fetch.calls, joined: join?.calls ?? [], fetched }
}

test("an index whose workspace is on this PC is fetched at once", async () => {
  const result = transfer({ steps: [step("index", "guide"), step("document", "one")] })
  const { flow, compares, fetches, fetched } = fetching({ comparisons: [comparison({ onThisPc: false })], results: [result] })
  await flow.start()
  assert.deepEqual(compares.map(([request]) => request), [index])
  assert.deepEqual(fetches, [[index]])
  assert.deepEqual(fetched, [{ result, holdsIndex: true }])
  assert.deepEqual(flow.getSnapshot(), { phase: "done", result, holdsIndex: true })
})

test("a workspace that this PC lacks is joined only after the person agrees, and then the index is fetched", async () => {
  const result = transfer({ steps: [step("index", "guide")] })
  const { flow, fetches, joined } = fetching({
    comparisons: [comparison({ onThisPc: false, workspaceOnThisPc: false })], results: [result], joins: [new Error("The workspace could not be saved."), "joined"],
  })
  await flow.start()
  assert.deepEqual(flow.getSnapshot(), { phase: "join", busy: false })
  assert.deepEqual([joined.length, fetches.length], [0, 0])

  await flow.proceed()
  assert.deepEqual(flow.getSnapshot(), { phase: "join", busy: false, error: "The workspace could not be saved." })
  assert.equal(fetches.length, 0)

  await flow.proceed()
  assert.deepEqual([joined.length, fetches.length], [2, 1])
  assert.equal(flow.getSnapshot().phase, "done")
})

test("an installation that cannot join a workspace fetches nothing without it", async () => {
  const { flow, fetches } = fetching({ comparisons: [comparison({ onThisPc: false, workspaceOnThisPc: false })] })
  await flow.start()
  await flow.proceed()
  assert.deepEqual(flow.getSnapshot(), { phase: "join", busy: false })
  assert.equal(fetches.length, 0)
})

test("a run that stopped before the index was made leaves no copy to open, and the next run can make it", async () => {
  const stopped = transfer({ complete: false, stopped: "The host is not reachable.", steps: [step("index", "guide", "left", "The run stopped before it.")] })
  const halfway = transfer({ complete: false, stopped: "The host is not reachable.", steps: [step("index", "guide"), step("document", "one", "left", "The run stopped before it.")] })
  const { flow, fetched } = fetching({ comparisons: [comparison({ onThisPc: false })], results: [stopped, halfway, new Error("The host is not reachable."), transfer()] })
  await flow.start()
  await flow.proceed()
  assert.deepEqual(fetched.map(run => run.holdsIndex), [false, true])

  // The rest of the copy, after a request that failed as a whole.
  await flow.proceed()
  assert.deepEqual(flow.getSnapshot(), { phase: "failed", error: "The host is not reachable.", from: "fetch" })
  await flow.retry()
  assert.deepEqual(flow.getSnapshot(), { phase: "done", result: transfer(), holdsIndex: true })
})

test("an index whose answer was lost is no copy to open until a next run finds it", async () => {
  const lost = transfer({ complete: false, stopped: "The answer was lost.", steps: [step("index", "guide", "unconfirmed", "It may be on this PC.")] })
  const found = transfer({ steps: [step("index", "guide", "alreadyThere")] })
  const { flow, fetched } = fetching({ comparisons: [comparison({ onThisPc: false })], results: [lost, found] })
  await flow.start()
  await flow.proceed()
  assert.deepEqual(fetched.map(run => run.holdsIndex), [false, true])
})

test("a comparison that failed is tried again before anything is fetched", async () => {
  const { flow, compares, fetches } = fetching({ comparisons: [new Error("Nobody is signed in."), comparison()], results: [transfer()] })
  await flow.start()
  assert.deepEqual(flow.getSnapshot(), { phase: "failed", error: "Nobody is signed in.", from: "compare" })
  await flow.retry()
  assert.deepEqual([compares.length, fetches.length], [2, 1])
})

test("a run that the person cancels while it compares fetches nothing when the comparison still answers", async () => {
  const answer = later<IndexComparison>()
  const { flow, compares, fetches, fetched } = fetching({ comparisons: [answer.promise], results: [transfer()] })
  const started = flow.start()
  assert.equal(flow.cancel(), true)
  // The comparison reads the host, so it is stopped as well.
  assert.equal(compares[0][1]?.aborted, true)
  answer.give(comparison({ onThisPc: false }))
  await started
  assert.deepEqual([fetches, fetched], [[], []])
})

test("a run that the person leaves while the workspace is added fetches nothing after it", async () => {
  const joining = later<string>()
  const { flow, fetches, joined } = fetching({
    comparisons: [comparison({ onThisPc: false, workspaceOnThisPc: false })], results: [transfer()], joins: [joining.promise],
  })
  await flow.start()
  const proceeding = flow.proceed()
  assert.deepEqual(flow.getSnapshot(), { phase: "join", busy: true })
  assert.equal(flow.cancel(), true)
  joining.give("joined")
  await proceeding
  assert.deepEqual([joined.length, fetches.length], [1, 0])
})

test("a fetch that was sent cannot be cancelled and still tells what it did", async () => {
  const answer = later<IndexTransfer>()
  const { flow, fetched } = fetching({ comparisons: [comparison()], results: [answer.promise], request: { ...index, dossierId: "brief", takeHost: true } })
  const taking = flow.proceed()
  assert.equal(flow.getSnapshot().phase, "fetching")
  assert.equal(flow.cancel(), false)
  const result = transfer({ dossierId: "brief", steps: [step("dossier", "brief")] })
  answer.give(result)
  await taking
  assert.deepEqual(flow.getSnapshot(), { phase: "done", result, holdsIndex: true })
  assert.equal(fetched.length, 1)
})

test("the version of the host replaces a dossier only after the person's yes to that dossier", async () => {
  const request = { ...index, dossierId: "brief", takeHost: true }
  const { flow, compares, fetches, fetched } = fetching({ results: [transfer({ dossierId: "brief", steps: [step("dossier", "brief")] })], request })
  assert.deepEqual(flow.getSnapshot(), { phase: "confirm" })
  await flow.start()
  assert.deepEqual(flow.getSnapshot(), { phase: "confirm" })
  assert.equal(fetches.length, 0)

  await flow.proceed()
  assert.deepEqual(fetches, [[request]])
  assert.equal(compares.length, 0)
  assert.equal(fetched[0].holdsIndex, true)
})

test("what a fetch brought waits for the page that shows it until it is dismissed", () => {
  const arrivals = createArrivals()
  let changes = 0
  const stop = arrivals.subscribe(() => { changes++ })
  const result = transfer()
  arrivals.set(result)
  assert.equal(arrivals.getSnapshot(), result)
  arrivals.dismiss()
  assert.equal(arrivals.getSnapshot(), undefined)
  stop()
  arrivals.set(result)
  assert.equal(changes, 2)
})
