import type { ReviewRecord } from "./review-contracts.ts"
import type { ReviewReader } from "./review-gateway.ts"
import type { ReviewStateStore } from "./review-state.ts"

export type ReadOutcome = "loaded" | "failed" | "cancelled"
type RefreshReason = "startup" | "user" | "decision"
const cancelled = () => new DOMException("Review session ended.", "AbortError")

class SupersededFlagRead extends DOMException {
  constructor() { super("The Flag evidence changed. Reload its current revision.", "AbortError") }
}

export function createReviewQueries(gateway: ReviewReader, state: ReviewStateStore) {
  let session: AbortController | undefined
  let page: AbortController | undefined
  let startupOverview: Promise<ReadOutcome> | undefined
  let generation = 0
  let selected: { record: ReviewRecord; observation: { started: boolean; revisionId?: string }; controller: AbortController; promise: Promise<void> } | undefined
  function overviewRevision(record: ReviewRecord) {
    const snapshot = state.getSnapshot().snapshot
    const items = record.kind === "Flag" ? snapshot.flags.items : snapshot.findings.items
    return items.find(item => item.id === record.id)?.revision.id
  }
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
    startupOverview = undefined
    selected?.controller.abort()
    selected = undefined
    invalidatePage()
  }
  async function readFindingDetail(id: string, signal?: AbortSignal) {
    const active = requireSession()
    const combined = signal ? AbortSignal.any([active, signal]) : active
    async function read() {
      combined.throwIfAborted()
      const readVersion = state.captureRead()
      const commentReadVersion = state.captureCommentRead()
      const detail = await gateway.readFindingDetail(id, combined)
      combined.throwIfAborted()
      if (!isCurrent(active)) throw cancelled()
      return state.finding(detail, readVersion, commentReadVersion)
    }
    const detail = (await read()) ?? (await read())
    if (!detail) throw new DOMException("The Finding evidence changed. Reload its current revision.", "AbortError")
    return detail
  }
  async function readDetail(kind: "Finding" | "Flag", id: string, signal?: AbortSignal) {
    if (kind === "Finding") {
      const detail = await readFindingDetail(id, signal)
      return detail.publicationHistoryUnavailable?.comments ? undefined : detail.comments
    }
    const active = requireSession()
    const combined = signal ? AbortSignal.any([active, signal]) : active
    combined.throwIfAborted()
    const readVersion = state.captureRead()
    const detail = await gateway.readFlagDetail(id, combined)
    combined.throwIfAborted()
    if (!isCurrent(active)) throw cancelled()
    if (!state.flag(detail, readVersion)) throw new SupersededFlagRead()
  }
  async function selectDetail(record: ReviewRecord | null, restart = false): Promise<void> {
    if (!record) {
      selected?.controller.abort()
      selected = undefined
      state.select(null, "idle")
      return
    }
    const active = requireSession()
    if (!restart && selected?.record.id === record.id && selected.record.kind === record.kind) return selected.promise
    selected?.controller.abort()
    const controller = new AbortController()
    state.select(record, "loading")
    const observation: { started: boolean; revisionId?: string } = { started: false }
    const read = () => {
      observation.started = true
      observation.revisionId = overviewRevision(record)
      return readDetail(record.kind, record.id, controller.signal)
    }
    // A bookmarked Flag must read after the overview captures its snapshot.
    const overview = record.kind === "Flag" ? startupOverview : undefined
    const request = (overview ? overview.then(read) : read()).catch(error => {
      if (error instanceof SupersededFlagRead) return read()
      throw error
    }).then(() => {
      if (isCurrent(active) && !controller.signal.aborted) state.select(record, "ready")
    }, () => {
      if (isCurrent(active) && !controller.signal.aborted) {
        state.select(record, "failed")
      }
    }).finally(() => { if (selected?.controller === controller) selected = undefined })
    selected = { record, observation, controller, promise: request }
    return request
  }
  function reloadSelectedFlag(id: string) {
    const record = state.getSnapshot().selectedDetail.record
    if (record?.kind === "Flag" && record.id === id) return selectDetail(record, true)
  }
  function refreshSelectedDetail(reason: RefreshReason | "pagination") {
    const current = state.getSnapshot()
    const record = current.selectedDetail.record
    if (!record) return
    if (record.kind === "Flag") {
      if (reason === "startup") return
      const revisionId = overviewRevision(record)
      if (reason === "user" && !revisionId) return selectDetail(record, true)
      if (current.flagDetails[record.id]) return
      if (selected) {
        if (!selected.observation.started || !revisionId || revisionId === selected.observation.revisionId) return
        return selectDetail(record, true)
      }
    } else {
      const revisionId = overviewRevision(record)
      if (selected) {
        if (!selected.observation.started || !revisionId || revisionId === selected.observation.revisionId) return
        // Keep the first read through startup, but let a user retry it after the first overview fails.
        if (!selected.observation.revisionId && reason !== "user") return
        return selectDetail(record, true)
      }
      if (reason !== "user" && current.findingDetails[record.id]) return
      if (reason === "pagination" && !revisionId) return
    }
    return selectDetail(record)
  }
  async function refresh(reason: RefreshReason): Promise<ReadOutcome> {
    const active = requireSession()
    invalidatePage()
    const version = generation
    const controller = new AbortController()
    page = controller
    const signal = AbortSignal.any([active, controller.signal])
    state.overview("loading")
    try {
      const readVersion = state.captureRead()
      const snapshot = await gateway.readReviewOverview({}, signal)
      if (signal.aborted || version !== generation || !isCurrent(active)) return "cancelled"
      state.replace(snapshot, readVersion)
      state.overview("ready")
      await refreshSelectedDetail(reason)
      return "loaded"
    } catch {
      if (signal.aborted || version !== generation || !isCurrent(active)) return "cancelled"
      state.overview("failed", reason === "decision" ? "after-decision" : reason === "startup" ? "initial" : "refresh")
      return "failed"
    }
  }
  async function start(retain = false) {
    dispose()
    session = new AbortController()
    if (!retain) state.reset()
    const overview = refresh("startup").finally(() => {
      if (startupOverview === overview) startupOverview = undefined
    })
    startupOverview = overview
    return overview
  }
  async function loadMore(): Promise<ReadOutcome> {
    const active = requireSession()
    const current = state.getSnapshot()
    if (current.overview.status === "loading") return "cancelled"
    if (current.snapshot.findings.nextCursor === null && current.snapshot.flags.nextCursor === null) return "loaded"
    const version = generation
    const controller = new AbortController()
    page = controller
    const signal = AbortSignal.any([active, controller.signal])
    state.overview("loading")
    try {
      const readVersion = state.captureRead()
      const snapshot = await gateway.readReviewOverview({
        findingCursor: current.snapshot.findings.nextCursor ?? 0, flagCursor: current.snapshot.flags.nextCursor ?? 0,
      }, signal)
      if (signal.aborted || version !== generation || !isCurrent(active)) return "cancelled"
      state.append(snapshot, readVersion)
      state.overview("ready")
      await refreshSelectedDetail("pagination")
      return "loaded"
    } catch {
      if (signal.aborted || version !== generation || !isCurrent(active)) return "cancelled"
      state.overview("failed", "refresh")
      return "failed"
    }
  }
  return { start, dispose, refresh, loadMore, readDetail, readFindingDetail, selectDetail, reloadSelectedFlag, requireSession, isCurrent, invalidatePage }
}
