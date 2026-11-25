import type { ReviewReader } from "./review-gateway.ts"
import type { ReviewStateStore } from "./review-state.ts"

export type ReadOutcome = "loaded" | "failed" | "cancelled"
type RefreshReason = "startup" | "user" | "decision"
const cancelled = () => new DOMException("Review session ended.", "AbortError")

export function createReviewQueries(gateway: ReviewReader, state: ReviewStateStore) {
  let session: AbortController | undefined
  let page: AbortController | undefined
  let generation = 0
  let selected: { id: string; controller: AbortController; promise: Promise<void> } | undefined
  function requireSession() {
    if (!session || session.signal.aborted) throw cancelled()
    return session.signal
  }
  const isCurrent = (signal: AbortSignal) => session?.signal === signal && !signal.aborted
  function invalidatePage() {
    generation++
    page?.abort()
    page = undefined
  }
  function dispose() {
    session?.abort()
    session = undefined
    selected?.controller.abort()
    selected = undefined
    invalidatePage()
  }
  async function readDetail(kind: "Finding" | "Flag", id: string, signal?: AbortSignal) {
    const active = requireSession()
    const combined = signal ? AbortSignal.any([active, signal]) : active
    combined.throwIfAborted()
    if (kind === "Finding") {
      const detail = await gateway.readFindingDetail(id, combined)
      combined.throwIfAborted()
      if (!isCurrent(active)) throw cancelled()
      state.finding(detail)
    } else {
      const readVersion = state.captureFlagRead()
      const detail = await gateway.readFlagDetail(id, combined)
      combined.throwIfAborted()
      if (!isCurrent(active)) throw cancelled()
      if (!state.flag(detail, readVersion))
        throw new DOMException("The Flag evidence changed. Reload its current revision.", "AbortError")
    }
  }
  async function selectFinding(id: string | null, force = false): Promise<void> {
    if (!id) {
      selected?.controller.abort()
      selected = undefined
      state.select(null, "idle")
      return
    }
    const active = requireSession()
    if (selected?.id === id && !force) return selected.promise
    selected?.controller.abort()
    const controller = new AbortController()
    state.select(id, "loading")
    const request = readDetail("Finding", id, controller.signal).then(() => {
      if (isCurrent(active) && !controller.signal.aborted) state.select(id, "ready")
    }, () => {
      if (isCurrent(active) && !controller.signal.aborted) {
        state.select(id, "failed")
      }
    }).finally(() => { if (selected?.controller === controller) selected = undefined })
    selected = { id, controller, promise: request }
    return request
  }
  async function refresh(reason: RefreshReason): Promise<ReadOutcome> {
    const active = requireSession()
    invalidatePage()
    const version = generation
    const controller = page = new AbortController()
    const signal = AbortSignal.any([active, controller.signal])
    state.overview("loading")
    try {
      const readVersion = state.captureFlagRead()
      const snapshot = await gateway.readReviewOverview({}, signal)
      if (signal.aborted || version !== generation || !isCurrent(active)) return "cancelled"
      state.replace(snapshot, readVersion)
      state.overview("ready")
      const selectedId = state.getSnapshot().selectedFinding.id
      if (selectedId && (reason === "user" || !state.getSnapshot().findingDetails[selectedId]) && !selected)
        await selectFinding(selectedId, true)
      return "loaded"
    } catch {
      if (signal.aborted || version !== generation || !isCurrent(active)) return "cancelled"
      state.overview("failed", reason === "decision" ? "after-decision" : reason === "startup" ? "initial" : "refresh")
      return "failed"
    }
  }
  async function start() {
    dispose()
    session = new AbortController()
    state.reset()
    return refresh("startup")
  }
  async function loadMore(): Promise<ReadOutcome> {
    const active = requireSession()
    const current = state.getSnapshot()
    if (current.overview.status === "loading") return "cancelled"
    if (current.snapshot.findings.nextCursor === null && current.snapshot.flags.nextCursor === null) return "loaded"
    const version = generation
    const controller = page = new AbortController()
    const signal = AbortSignal.any([active, controller.signal])
    state.overview("loading")
    try {
      const readVersion = state.captureFlagRead()
      const snapshot = await gateway.readReviewOverview({
        findingCursor: current.snapshot.findings.nextCursor ?? 0, flagCursor: current.snapshot.flags.nextCursor ?? 0,
      }, signal)
      if (signal.aborted || version !== generation || !isCurrent(active)) return "cancelled"
      state.append(snapshot, readVersion)
      state.overview("ready")
      return "loaded"
    } catch {
      if (signal.aborted || version !== generation || !isCurrent(active)) return "cancelled"
      state.overview("failed", "refresh")
      return "failed"
    }
  }
  return { start, dispose, refresh, loadMore, readDetail, selectFinding, requireSession, isCurrent, invalidatePage }
}
