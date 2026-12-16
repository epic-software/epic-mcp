import assert from "node:assert/strict"
import { test } from "node:test"
import selective from "../../../tests/Payloads/reviews_live_read/selective.json" with { type: "json" }
import completed from "../../../tests/Payloads/reviews_live_apply/completed.json" with { type: "json" }
import { liveParsers } from "../src/features/reviews/live-tools.ts"
import { checkpoints, duration } from "../src/features/reviews/live-timeline.ts"

const scan = liveParsers.reviews_live_apply(completed, "").scans![0]

test("selecting a second flag keeps the first pending without inventing confirmations", () => {
  const pair = liveParsers.reviews_live_read(selective, "").scans![0]
  assert.equal(pair.tracks?.length, 2)
  assert.notEqual(pair.tracks![0].revision, pair.tracks![1].revision)
  const selected = pair.tracks![1]
  assert.equal(selected.index, 1)
  assert.equal(selected.preview, null)
  const end = checkpoints(pair).at(-1)!
  assert.deepEqual([end.checked, end.open, end.confirmed], [2, 2, 0])
})

test("live review counts agent reports once and keeps the unverified flag open", () => {
  const events = checkpoints({ ...scan, assignments: [scan.assignments[0], { ...scan.assignments[1]!, verdict: "flag" }] })
  assert.deepEqual(events.map(event => event.kind), ["queued", "started", "flagged", "flagged", "verifying", "confirmed"])
  assert.deepEqual(events.map(event => event.steps), [[0, 0], [1, 1], [1, 2], [2, 2], [2, 2], [3, 2]])
  assert.deepEqual(events.map(event => event.open), [0, 0, 1, 2, 2, 1])
  const final = events.at(-1)!
  assert.equal(final.checked, 2)
  assert.equal(final.confirmed, 1)
  assert.equal(duration(final.at - events[0].at), "00:22")
})

test("a refutation closes a flag while an inconclusive check leaves it open", () => {
  for (const verdict of ["refuted", "inconclusive"]) {
    const verification = { ...scan.verification!, result: { ...scan.verification!.result, verdict } }
    const final = checkpoints({ ...scan, verification, finding: null }).at(-1)!
    assert.equal(final.open, verdict === "refuted" ? 0 : 1)
    assert.equal(final.confirmed, 0)
    assert.equal(final.kind, verdict)
  }
})

test("a stopped single-agent run preserves real phase times without fabricating a result", () => {
  const timing = { verifying: null, running: "2026-12-15T14:00:02Z", ended: "2026-12-15T14:00:05Z" }
  const events = checkpoints({ ...scan, timing, step: { ...scan.step, phase: "Stopped", completed: 0 },
    intent: { ...scan.intent, checks: ["One check"] }, assignments: [null], verification: null, finding: null })
  assert.deepEqual(events.map(e => e.title), ["Scan queued", "Check started", "Scan stopped"])
  assert.deepEqual(events.map(e => e.kind), ["queued", "started", "stopped"])
  assert.deepEqual(events.map(e => e.checked), [0, 0, 0])
  assert.equal(duration(events.at(-1)!.at - events[0].at), "00:05")
})

test("failed and clean runs have distinct terminal markers without a verifier", () => {
  for (const phase of ["Failed", "Completed"]) {
    const events = checkpoints({ ...scan, step: { ...scan.step, phase }, verification: null, finding: null,
      assignments: phase === "Failed" ? [null, null] : [scan.assignments[1], scan.assignments[1]] })
    assert.equal(events.at(-1)?.kind, phase === "Failed" ? "failed" : "completed")
    assert.equal(events.filter(e => e.kind === "reported").length, phase === "Failed" ? 0 : 2)
  }
})
