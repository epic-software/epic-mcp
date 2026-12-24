import assert from "node:assert/strict"
import { test } from "node:test"
import type { IndexScope } from "@epic/web-features/knowledge-index/navigation"
import type { NamedStorage } from "../src/features/index/index-storage.ts"
import { createFetchFlow, type FetchFlow } from "../src/features/index/local-copy/fetch-flow.ts"
import type { IndexTransfer } from "../src/features/index/local-copy/local-copy.ts"
import { createOpenRun, type OpenRunStore } from "../src/features/index/local-copy/open-run.ts"
import { answering, index, later, step, transfer } from "./index-local-copy-fixtures.ts"

const request = { ...index, dossierId: "brief", takeHost: true }
const result = transfer({ dossierId: "brief", steps: [step("dossier", "brief")] })

/** A page that keeps what it was told. */
function page(runs: OpenRunStore) {
  const told: string[] = []
  return { told, enter: () => runs.enter({
    settled: (target: IndexScope, changed: NamedStorage) => { told.push(`settled ${target.shortKey} ${changed}`) },
    openCopy: (copy: IndexTransfer) => { told.push("open " + copy.index.shortKey) },
  }) }
}

/** A fetch that its page opens, with an answer that the test gives. */
function opened(runs: OpenRunStore, owner: object) {
  const answer = later<IndexTransfer>()
  const fetches = answering<[unknown], IndexTransfer>(answer.promise)
  const flow: FetchFlow = createFetchFlow({
    tools: { compare: () => assert.fail("Compared."), fetch: fetches.answer }, request,
    onSettled: () => runs.settled(index, "local"), onFetched: done => runs.fetched(flow, done),
  })
  const dialog = { kind: "fetch", title: "Fetch", description: "", workspaceName: "Research", flow } as const
  runs.open(dialog, owner)
  return { flow, dialog, fetches: fetches.calls, give: () => answer.give(result) }
}

test("a dialog whose run sent nothing ends when the person leaves its page", async () => {
  const runs = createOpenRun()
  const [first, second] = [{}, {}]
  const { flow, dialog, fetches } = opened(runs, first)
  assert.equal(runs.dialogOf(first), dialog)
  assert.equal(runs.dialogOf(second), undefined)
  runs.leave()
  assert.equal(runs.dialogOf(first), undefined)
  await flow.proceed()
  assert.deepEqual(fetches, [])
})

test("a run on its way keeps its dialog for the next page, and its end reaches that page and opens nothing by itself", async () => {
  const runs = createOpenRun()
  const [first, second] = [{}, {}]
  const [started, next] = [page(runs), page(runs)]
  started.enter()
  const { flow, dialog, give } = opened(runs, first)
  const taking = flow.proceed()
  runs.leave()
  next.enter()
  assert.equal(runs.dialogOf(second), dialog)

  give()
  await taking
  assert.deepEqual([started.told, next.told], [[], ["settled guide local"]])
  assert.equal(runs.dialogOf(second), dialog)
  // The person read it and goes on.
  runs.leave()
  assert.equal(runs.dialogOf(second), undefined)
})

test("a run whose page is hidden reaches that page, and one that the person waited for opens the copy", async () => {
  const runs = createOpenRun()
  const hidden = page(runs)
  hidden.enter()
  const left = opened(runs, hidden)
  const first = left.flow.proceed()
  // A hidden page leaves and nothing else enters.
  runs.leave()
  left.give()
  await first
  assert.deepEqual(hidden.told, ["settled guide local"])
  assert.equal(runs.dialogOf(hidden), left.dialog)

  const stayed = opened(runs, hidden)
  const second = stayed.flow.proceed()
  stayed.give()
  await second
  assert.deepEqual(hidden.told.slice(1), ["settled guide local", "open guide"])
})

test("a new dialog ends the one before it", async () => {
  const runs = createOpenRun()
  const owner = {}
  const first = opened(runs, owner)
  const second = opened(runs, owner)
  assert.equal(runs.dialogOf(owner), second.dialog)
  await first.flow.proceed()
  assert.deepEqual(first.fetches, [])
  runs.close()
  assert.equal(runs.dialogOf(owner), undefined)
})
