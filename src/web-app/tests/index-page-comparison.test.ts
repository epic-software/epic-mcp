import assert from "node:assert/strict"
import { test } from "node:test"
import { ToolError } from "../src/tools/tool-client.ts"
import type { CompareRequest, IndexComparison } from "../src/features/index/local-copy/local-copy.ts"
import { createPageComparison, lastComparison } from "../src/features/index/local-copy/page-comparison.ts"
import { answering, comparison, index, thing } from "./index-local-copy-fixtures.ts"
import { refusal } from "./index-local-copy-refusal.ts"

const other = { ...index, shortKey: "handbook" }
const settle = () => new Promise(resolve => setImmediate(resolve))

function page(...answers: (IndexComparison | Error | Promise<IndexComparison>)[]) {
  const compare = answering<[CompareRequest, AbortSignal?], IndexComparison>(...answers)
  return { store: createPageComparison({ compare: compare.answer }), calls: compare.calls }
}

test("a page compares its index once, and again only for something the comparison does not know", async () => {
  const known = comparison({ things: [thing("document", "one", "same")] })
  const grown = comparison({ things: [thing("document", "one", "same"), thing("document", "two", "onlyLocal")] })
  const { store, calls } = page(known, grown)

  store.show(index, {})
  store.show(index, {})
  await settle()
  store.show(index, { documents: [{ id: "one" }] })
  await settle()
  assert.equal(calls.length, 1)
  assert.deepEqual(calls[0][0], index)

  store.show(index, { documents: [{ id: "one" }, { id: "two" }] })
  assert.equal(store.getSnapshot().phase, "comparing")
  // The marks of the last comparison stay while the new one runs.
  assert.equal(lastComparison(store.getSnapshot()), known)
  await settle()
  assert.equal(lastComparison(store.getSnapshot()), grown)
  assert.equal(calls.length, 2)
})

test("a comparison that cannot explain the page is not repeated without end", async () => {
  const { store, calls } = page(comparison(), comparison())
  const shown = { documents: [{ id: "stray" }] }
  for (let render = 0; render < 5; render++) {
    store.show(index, shown)
    await settle()
  }
  assert.equal(calls.length, 2)
})

test("another index starts without the marks of the one before, and a late answer does not replace it", async () => {
  let late: (value: IndexComparison) => void = () => {}
  const second = comparison({ index: other })
  const { store, calls } = page(new Promise<IndexComparison>(resolve => { late = resolve }), second)

  store.show(index, {})
  store.show(other, {})
  assert.equal(lastComparison(store.getSnapshot()), undefined)
  assert.equal(calls[0][1]?.aborted, true)
  await settle()
  late(comparison())
  await settle()
  assert.equal(lastComparison(store.getSnapshot()), second)
})

test("a publish that ends after the page went on to another index leaves the marks of that index alone", async () => {
  const second = comparison({ index: other })
  const { store, calls } = page(comparison(), second, comparison())
  store.show(index, {})
  await settle()
  store.show(other, {})
  await settle()

  await store.settled(index)
  assert.equal(calls.length, 2)
  assert.equal(lastComparison(store.getSnapshot()), second)

  await store.settled(other)
  assert.deepEqual(calls[2][0], other)
})

test("a comparison that failed keeps the last marks, waits for the person and can be tried again", async () => {
  const first = comparison()
  const { store, calls } = page(first, new Error("The host is not reachable."), comparison())
  store.show(index, {})
  await settle()
  await store.compare(index)
  const failed = store.getSnapshot()
  assert.equal(failed.phase === "failed" && failed.error, "The host is not reachable.")
  assert.equal(lastComparison(failed), first)

  store.show(index, { documents: [{ id: "new" }] })
  assert.equal(calls.length, 2)
  await store.compare(index)
  assert.equal(store.getSnapshot().phase, "ready")
})

test("a host that says in its own words that something is not connected to a host can be asked again", async () => {
  const denied = new ToolError("rejected", "index_local_copy_compare", "Your account is not connected to a host group.", { code: "MOD106" })
  const { store } = page(denied, comparison())
  store.show(index, {})
  await settle()
  const failed = store.getSnapshot()
  assert.equal(failed.phase === "failed" && failed.error, "Your account is not connected to a host group.")
  await store.compare(index)
  assert.equal(store.getSnapshot().phase, "ready")
})

test("an installation without a host is asked once and shows nothing", async () => {
  const { store, calls } = page(refusal("connection"))
  store.show(index, {})
  await settle()
  assert.deepEqual(store.getSnapshot(), { phase: "standalone" })
  store.show(other, {})
  await store.compare(index)
  assert.deepEqual(store.getSnapshot(), { phase: "standalone" })
  assert.equal(calls.length, 1)
})
