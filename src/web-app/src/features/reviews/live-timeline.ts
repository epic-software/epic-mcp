import type { Scan } from "./live-tools.ts"

export type Checkpoint = {
  kind: "queued" | "started" | "reported" | "flagged" | "verifying" | "confirmed" | "refuted" | "inconclusive" | "completed" | "stopped" | "failed"
  at: number
  title: string
  detail: string
  assignment?: number
  steps: number[]
  checked: number
  open: number
  confirmed: number
}

export const inProgress = (scan: Scan) => ["Queued", "Running", "Investigating", "Verifying"].includes(scan.step.phase)
export function duration(ms: number) {
  const seconds = Math.floor(Math.max(0, ms) / 1000)
  return [Math.floor(seconds / 60), seconds % 60].map(n => String(n).padStart(2, "0")).join(":")
}
export const utc = (at: number) => new Date(at).toISOString().slice(11, 19)

// Each assignment has a launch and a result. Only the selected flag has an independent third step.
// Older journals contain provider times but no platform phase timestamps.
export function checkpoints(scan: Scan): Checkpoint[] {
  const events: Checkpoint[] = []
  const steps = scan.intent.checks.map(() => 0)
  const first = scan.assignments.findIndex(item => item?.verdict === "flag")
  const results = scan.assignments.flatMap((result, index) => result ? [{ result, index }] : [])
    .sort((a, b) => Date.parse(a.result.finished) - Date.parse(b.result.finished))
  const proof = scan.verification?.result
  const start = Date.parse(scan.queuedAt)
  let checked = 0, open = 0, confirmed = 0
  function add(kind: Checkpoint["kind"], at: number, title: string, detail: string, assignment?: number) {
    // Host and PC clocks can differ. Keep causal order without rewriting the audit record.
    events.push({ kind, at: Math.max(events.at(-1)?.at ?? start, at), title, detail, assignment,
      steps: [...steps], checked, open, confirmed })
  }
  add("queued", start, "Scan queued", "Epic locked the brief and pinned HEAD to " + scan.manifest.head.slice(0, 7) + ".")
  const running = scan.timing?.running
  if (running || results.length || ["Running", "Investigating", "Verifying"].includes(scan.step.phase)) {
    steps.fill(1)
    const at = running ? Date.parse(running) : results.length ? Math.min(...results.map(r => Date.parse(r.result.started))) : start
    add("started", at, steps.length === 2 ? "Two checks started" : "Check started", scan.manifest.model + " · " + scan.intent.checks.join(" · "))
  }
  for (const { result, index } of results) {
    steps[index] = 2
    checked++
    if (result.verdict === "flag") open++
    add(result.verdict === "flag" ? "flagged" : "reported", Date.parse(result.finished), "Agent " + (index + 1) + (result.verdict === "flag" ? " raised a flag" : " finished without a flag"),
      result.title || scan.intent.checks[index], index)
  }
  if (first >= 0 && (proof || scan.timing?.verifying || scan.step.phase === "Verifying")) {
    const at = scan.timing?.verifying ?? proof?.started
    const claim = scan.assignments[first]!
    add("verifying", at ? Date.parse(at) : events.at(-1)!.at, "Independent check started",
      "Checking " + claim.file.split("/").at(-1) + " · Line " + claim.line + " on " + scan.manifest.head.slice(0, 7) + ".", first)
  }
  if (first >= 0 && proof) {
    steps[first] = 3
    if (proof.verdict !== "inconclusive") open--
    if (scan.finding) confirmed++
    add(scan.finding ? "confirmed" : proof.verdict === "refuted" ? "refuted" : "inconclusive",
      Date.parse(proof.finished), scan.finding ? "Finding confirmed locally" :
      proof.verdict === "refuted" ? "Flag ruled out" : "Check inconclusive", proof.impact || proof.title || proof.evidence, first)
  }
  if (["Failed", "Stopped"].includes(scan.step.phase)) {
    add(scan.step.phase === "Failed" ? "failed" : "stopped", scan.timing?.ended ? Date.parse(scan.timing.ended) : events.at(-1)!.at,
      scan.step.phase === "Failed" ? "Scan failed" : "Scan stopped", scan.notice || "The scan ended before all checks finished.")
  } else if (!proof && scan.step.phase === "Completed") {
    add("completed", scan.timing?.ended ? Date.parse(scan.timing.ended) : events.at(-1)!.at, "Review complete",
      open ? "Unverified flags remain private." : "No flags were raised.")
  }
  // Resolution attempts change the lifecycle, not the original number of reports or findings.
  const history = (scan.tracks ?? []).flatMap(track => [
    ...track.history.map(action => ({ track, action, at: Date.parse(action.at) })),
    ...(track.pending ? [{ track, action: null, at: Date.parse(track.pending.started) }] : []),
  ]).sort((a, b) => a.at - b.at)
  for (const { track, action, at } of history) {
    const n = track.index
    const title = scan.assignments[n]!.title
    if (!action) {
      add("verifying", at, track.pending?.resolution ? "Checking resolution" : "Independent check started", title, n)
    } else if (action.proof && !action.request.resolution) {
      steps[n] = 3
      if (action.outcome !== "inconclusive") open--
      if (action.outcome === "confirmed") confirmed++
      add(action.outcome === "confirmed" ? "confirmed" : action.outcome === "refuted" ? "refuted" : "inconclusive",
        at, action.outcome === "confirmed" ? "Finding confirmed locally" : action.outcome === "refuted" ? "Flag ruled out" : "Check inconclusive", title, n)
    } else if (action.proof) {
      add(action.outcome === "inconclusive" ? "inconclusive" : action.state === "Resolved" ? "confirmed" : "flagged",
        at, action.outcome === "inconclusive" ? "Resolution inconclusive" : action.state === "Resolved" ? "Resolution verified" : "Finding reopened", title, n)
    } else {
      add(action.outcome === "Decision" ? "completed" : action.outcome === "Stopped" ? "stopped" : "failed", at,
        action.outcome === "Decision" ? action.state : "Check " + action.outcome.toLowerCase(), action.reason || title, n)
    }
  }
  return events
}
