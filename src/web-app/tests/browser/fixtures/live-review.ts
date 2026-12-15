import completed from "../../../../../tests/Payloads/reviews_live_apply/completed.json"
import empty from "../../../../../tests/Payloads/reviews_live_read/empty.json"
import type { Tool } from "./fake-host"

export function liveReviewTools(): Record<string, Tool> {
  const scan = completed.scans[0]
  let queued = false
  let published = false
  const now = "2026-12-15T14:01:00Z"
  const reply: Tool = args => {
    const command = args?.request as { action: string; digest?: string; scanId?: string }
    const ok = (structuredContent: Record<string, unknown>) => ({ content: [], structuredContent })
    if (command.action === "sources") return ok({ ...empty, sources: scan.intent.context })
    if (command.action === "preview") return ok({ ...empty, preview: { manifest: scan.manifest, intent: scan.intent, fingerprint: "key" } })
    if (command.action === "queue" && command.digest === scan.manifest.digest) queued = true
    if (command.action === "publish" && command.scanId === scan.manifest.scanId && command.digest === scan.step.projectionHash) published = true
    if (command.action === "shared") return ok({ ...empty, shared: published ? [{ finding: scan.finding, publishedAt: now }] : [] })
    if (published) return ok({ ...completed, scans: [{ ...scan, publishedAt: now, step: { ...scan.step, phase: "Published" } }] })
    return ok(queued ? completed : empty)
  }
  return { reviews_live_read: reply, reviews_live_apply: reply }
}
