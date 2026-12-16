import completed from "../../../../../tests/Payloads/reviews_live_apply/completed.json"
import empty from "../../../../../tests/Payloads/reviews_live_read/empty.json"
import selective from "../../../../../tests/Payloads/reviews_live_read/selective.json"
import { liveParsers, type Track } from "../../../src/features/reviews/live-tools"
import type { Tool } from "./fake-host"

export function liveReviewTools(follow = false, failed = false, separate = false): Record<string, Tool> {
  let reads = 0
  let opened: number | undefined
  const scan = completed.scans[0]
  const fresh = liveParsers.reviews_live_read(structuredClone(selective), "")
  const current = fresh.scans![0]
  const receipts: { update: NonNullable<Track["preview"]>; at: string; author: string }[] = []
  let queued = false
  let published = false
  const now = "2026-12-15T14:01:00Z"
  const reply: Tool = args => {
    const command = args?.request as { action: string; cursor?: string; before?: number; findingId?: string; digest?: string; scanId?: string; revision?: string; version?: number; decision?: string; flagId?: string; head?: string; requestId?: string }
    const ok = (structuredContent: Record<string, unknown>) => ({ content: [], structuredContent })
    if (separate) {
      const fixed = "b".repeat(40)
      const track = current.tracks!.find(t => t.flagId === command.flagId)
      if (command.action === "read") return ok(fresh)
      if (command.action === "target") return ok({ ...empty, target: { head: fixed, branch: "fix/cancellation" } })
      if (command.action === "shared" || command.action === "detail") {
        const latest = receipts.at(-1)
        if (!latest) return ok({ ...empty, shared: [] })
        const { finding, state } = latest.update
        if (command.action === "shared") {
          const { scanId, findingId, title, location } = finding
          const item = { scanId, findingId, title, location, state, author: "A. Reviewer", publishedAt: now, updatedAt: now }
          // The second page repeats the finding of the first next to a new one. The list shows the repeated finding once.
          return command.cursor === "more" ? ok({ ...empty, shared: [item, { ...item, title: "Older issue", findingId: "older" }] }) :
            ok({ ...empty, shared: [item], next: "more" })
        }
        if (command.scanId !== finding.scanId || command.findingId !== finding.findingId) throw new Error("Missing detail identity")
        const history = receipts.map(({ update, at, author }) => {
          const { finding: _original, ...fields } = update
          return { ...fields, at, author }
        })
        return ok({ ...empty, detail: { finding, publishedAt: now,
          history: command.before === 2 ? history.slice(0, 1) : history.slice(-1),
          before: command.before || history.length < 2 ? null : 2 } })
      }
      if (command.action !== "excerpt") {
        if (!track || !command.requestId || current.step.sequence !== command.version || command.revision !== track.revision ||
          command.scanId !== current.manifest.scanId) throw new Error("Missing flag identity or stale revision")
        const flag = current.assignments[track.index]!
        const resolution = command.action === "resolve"
        if (resolution && command.head !== fixed) throw new Error("Wrong target")
        const head = resolution ? fixed : current.manifest.head
        const request = { id: command.requestId, revision: track.revision, resolution, started: now, actor: "owner", model: "review-model",
          branch: resolution ? "fix/cancellation" : "main", head, tree: "tree", inputHash: "input" }
        if (command.action === "share") {
          if (!track.preview || !command.digest || command.digest !== track.approvalDigest) throw new Error("Unapproved record")
          receipts.push({ update: track.preview, at: now, author: "A. Reviewer" })
          track.publishedAt = now
          track.sharedThrough = track.history.length
          track.sharedVersion++
          track.approvalDigest = null
          track.preview = null
        } else {
          const outcome = resolution ? "refuted" : "confirmed"
          const cases = { trigger: "Allow(true)", actual: resolution ? "false" : "true", controlCase: "Allow(false)", controlActual: "true" }
          const proof = { flagId: track.flagId, branch: request.branch, head, tree: request.tree, inputHash: request.inputHash,
            policy: "behavior-v1", provider: "Codex CLI", intentDigest: current.manifest.digest, measured: cases,
            result: { ...current.assignments[0]!, check: cases, verdict: outcome, evidence: resolution ? "Cancelled orders are blocked." : "Dispatch has no guard.", control: "Pending orders can still be cancelled." } }
          track.state = command.decision ?? (resolution ? "Resolved" : "Open")
          track.history.push({ request, at: now, state: track.state, outcome: command.decision ? "Decision" : outcome,
            proof: command.decision ? null : proof, reason: null })
          track.finding ??= { ...scan.finding, scanId: current.manifest.scanId, title: flag.title }
          track.preview = { finding: track.finding, flagId: track.flagId, revision: track.revision, version: track.sharedVersion + 1,
            state: track.state, head, branch: request.branch, model: request.model, level: "Reproduced", checkedAt: now, checkHash: "check", verdict: outcome }
          track.approvalDigest = "approved-" + track.state
        }
        current.step.sequence++
        return ok(fresh)
      }
    }
    if (command.action === "excerpt" && (separate || command.scanId === scan.manifest.scanId) && command.digest === scan.finding.proofHash)
      return ok({ ...empty, excerpt: follow ? null : { firstLine: 1, line: 1, lines: [
        "bool Allow(bool dispatched) => true;", "bool IsPending(Order order) => !order.Dispatched;",
      ] } })
    if (command.action === "sources") return ok({ ...empty, sources: scan.intent.context })
    if (command.action === "preview") return ok({ ...empty, preview: { manifest: scan.manifest, intent: scan.intent, fingerprint: "key" } })
    if (command.action === "queue" && command.digest === scan.manifest.digest) queued = true
    if (command.action === "publish" && command.scanId === scan.manifest.scanId && command.digest === scan.step.projectionHash) published = true
    if (command.action === "shared") {
      const { scanId, findingId, title, location } = scan.finding
      return ok({ ...empty, shared: published ? [{ scanId, findingId, title, location, state: "Promoted", publishedAt: now, updatedAt: now }] : [] })
    }
    if (command.action === "detail" && command.findingId === scan.finding.findingId && command.scanId === scan.finding.scanId && published)
      return ok({ ...empty, detail: { finding: scan.finding, publishedAt: now, history: [] } })
    if (published) return ok({ ...completed, scans: [{ ...scan, publishedAt: now, step: { ...scan.step, phase: "Published" } }] })
    if (failed && command.action === "read") return ok({ ...completed, scans: [{
      ...scan, manifest: { ...scan.manifest, branch: "epic/platform-mcp" },
      step: { sequence: 2, phase: "Failed", completed: 0 }, timing: { running: scan.queuedAt, ended: now },
      assignments: [null, null], verification: null, finding: null, notice: "The checkout changed.",
    }] })
    if (follow && command.action === "read") {
      opened ??= performance.now()
      if (performance.now() - opened < 800) return ok(empty)
      const n = ++reads
      if (n > 3) return ok({ ...completed, scans: [{ ...scan, intent: { ...scan.intent,
        question: "Can a dispatched order be cancelled when support starts a batch cancellation and a second customer requests a refund after the dispatch confirmation has reached the warehouse?"
      } }] })
      const phase = n === 1 ? "Running" : n === 2 ? "Investigating" : "Verifying"
      return ok({ ...completed, scans: [{ ...scan, manifest: { ...scan.manifest, model: "review-latest" }, step: { sequence: n, phase, completed: n - 1 },
        timing: { running: scan.queuedAt, verifying: n === 3 ? scan.verification.result.started : null },
        assignments: [n > 2 ? scan.assignments[0] : null, n > 1 ? scan.assignments[1] : null], verification: null, finding: null }] })
    }
    return ok(queued ? completed : empty)
  }
  return { reviews_live_read: reply, reviews_live_apply: reply }
}
