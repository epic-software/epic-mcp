import assert from "node:assert/strict"
import { test } from "node:test"
import { createLiveReads, inBatches, liveListTargets } from "../../web-features/knowledge-index/live-reads.ts"

// The Index pages re-read a storage in the background only with a gap between re-reads, and show the answer of such a
// re-read only while no read in the foreground started after it.

function clock(start = 0) {
  let time = start
  return { now: () => time, advance: (by: number) => { time += by } }
}

test("no background re-read starts within 30 seconds of opening", () => {
  const time = clock()
  const reads = createLiveReads({ now: time.now })
  time.advance(29_999)

  assert.equal(reads.begin(), undefined)
})

test("a background re-read starts 30 seconds after opening", () => {
  const time = clock()
  const reads = createLiveReads({ now: time.now })
  time.advance(30_000)

  assert.notEqual(reads.begin(), undefined)
})

test("a background re-read within 30 seconds of the last one does not start", () => {
  const time = clock()
  const reads = createLiveReads({ now: time.now })
  time.advance(60_000)
  reads.begin()
  time.advance(29_999)

  assert.equal(reads.begin(), undefined)
})

test("the answer of a background re-read is the latest while nothing else started", () => {
  const time = clock()
  const reads = createLiveReads({ now: time.now })
  time.advance(60_000)
  const started = reads.begin()

  assert.equal(started !== undefined && reads.latest(started), true)
})

test("a read in the foreground makes the answer of an earlier background re-read stale", () => {
  const time = clock()
  const reads = createLiveReads({ now: time.now })
  time.advance(60_000)
  const started = reads.begin()
  reads.foreground()

  assert.equal(started !== undefined && reads.latest(started), false)
})

test("a later background re-read makes the answer of an earlier one stale", () => {
  const time = clock()
  const reads = createLiveReads({ now: time.now })
  time.advance(60_000)
  const first = reads.begin()
  time.advance(60_000)
  reads.begin()

  assert.equal(first !== undefined && reads.latest(first), false)
})

test("the tasks of a batch run with at most four at once", async () => {
  let running = 0
  let most = 0
  await inBatches(Array.from({ length: 10 }, (_, item) => item), 4, async () => {
    running++
    most = Math.max(most, running)
    await new Promise(resolve => setTimeout(resolve, 1))
    running--
  })

  assert.equal(most, 4)
})

test("a batch runs every task even when some fail", async () => {
  const ran: number[] = []
  await inBatches([1, 2, 3, 4, 5], 2, async item => {
    ran.push(item)
    if (item % 2) throw new Error("failed")
  })

  assert.deepEqual(ran.sort(), [1, 2, 3, 4, 5])
})

test("a read in the foreground does not move the gap", () => {
  const time = clock()
  const reads = createLiveReads({ now: time.now })
  time.advance(60_000)
  reads.foreground()

  assert.notEqual(reads.begin(), undefined)
})

test("a refresh moves the gap, so a re-read within 30 seconds after it does not start", () => {
  const time = clock()
  const reads = createLiveReads({ now: time.now })
  time.advance(60_000)
  reads.refreshed()
  time.advance(29_999)

  assert.equal(reads.begin(), undefined)
})

test("a re-read starts 30 seconds after a refresh", () => {
  const time = clock()
  const reads = createLiveReads({ now: time.now })
  time.advance(60_000)
  reads.refreshed()
  time.advance(30_000)

  assert.notEqual(reads.begin(), undefined)
})

test("a refresh makes the answer of an earlier background re-read stale", () => {
  const time = clock()
  const reads = createLiveReads({ now: time.now })
  time.advance(60_000)
  const started = reads.begin()
  reads.refreshed()

  assert.equal(started !== undefined && reads.latest(started), false)
})

type Shown = { key: string; state?: string }
const shownIndexes = (states: (string | undefined)[]): Shown[] => states.map((state, index) => ({ key: "i" + index, state }))
const keys = (indexes: Shown[]) => indexes.map(index => index.key)

test("with 20 indexes shown a background re-read reads all their lists, a failed one too", () => {
  const indexes = shownIndexes([undefined, "failed", "loading", ...Array<string>(17).fill("ready")])

  assert.deepEqual(keys(liveListTargets(indexes, index => index.state)), keys(indexes))
})

test("with 21 indexes shown a background re-read reads only the lists that were never asked for", () => {
  const indexes = shownIndexes([undefined, "failed", "loading", "unavailable", ...Array<string>(17).fill("ready")])

  assert.deepEqual(keys(liveListTargets(indexes, index => index.state)), ["i0"])
})

test("with 21 indexes shown a background re-read reads no list that failed", () => {
  const indexes = shownIndexes(["failed", ...Array<string>(20).fill("ready")])

  assert.deepEqual(liveListTargets(indexes, index => index.state), [])
})

test("a background re-read reads at most 20 lists that were never asked for", () => {
  const indexes = shownIndexes([...Array<string>(5).fill("ready"), ...Array<undefined>(25).fill(undefined)])

  assert.deepEqual(keys(liveListTargets(indexes, index => index.state)), keys(indexes.slice(5, 25)))
})