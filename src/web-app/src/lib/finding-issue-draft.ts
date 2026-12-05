import { ReviewWriteRejected } from "./review-gateway.ts"
import type { ConcernContentRevisionViewModel } from "../viewmodels/findings.ts"
import { findingIssueTitle, findingIssueBody, findingIssueTitleError, findingIssueBodyError } from "./finding-issue.ts"
import type { FindingIssueTarget, FindingIssueReceipt, OpenFindingIssue } from "./review-contracts.ts"

type Phase = "closed" | "loading" | "unavailable" | "draft" | "sending" | "uncertain" | "opened"
export interface IssueDraftSource {
  findingId: string
  content: ConcernContentRevisionViewModel
  readTarget(id: string): Promise<FindingIssueTarget>
  readAttempts(id: string, signal?: AbortSignal): Promise<readonly FindingIssueReceipt[]>
  publish(command: OpenFindingIssue): Promise<FindingIssueReceipt>
  remember(command: OpenFindingIssue | null): void
  previous: OpenFindingIssue | null
}
interface State {
  phase: Phase
  target: FindingIssueTarget | null
  repositoryUrl: string | null
  title: string
  body: string
  confirmed: boolean
  message: string
  issue: FindingIssueReceipt["issue"]
}
const unknown = "GitHub may have opened this issue. Check the recorded attempt or inspect the repository."

export function createFindingIssueDraft(source: IssueDraftSource) {
  let attempt = source.previous
  let followedOperationKey: string | null = null
  let rejected: OpenFindingIssue | null = null
  let checkedWithoutClaim = false
  let generation = 0
  let historyRead: AbortController | undefined
  const listeners = new Set<() => void>()
  let state: State = { phase: "closed", target: null, repositoryUrl: null, title: findingIssueTitle(source.content),
    body: findingIssueBody(source.content), confirmed: false, message: "", issue: null }
  function set(next: Partial<State>) {
    state = { ...state, ...next }
    listeners.forEach(listener => listener())
  }
  function remember(command: OpenFindingIssue | null) {
    attempt = command
    source.remember(command)
  }
  function opened(receipt: FindingIssueReceipt) {
    followedOperationKey = null
    remember(null)
    set({ phase: "opened", issue: receipt.issue, message: "" })
  }
  async function loadTarget(message = "") {
    const current = ++generation
    set({ phase: "loading", confirmed: false, message })
    try {
      const target = await source.readTarget(source.findingId)
      if (current !== generation) return
      set({ target, phase: target.acceptsIssues ? "draft" : "unavailable",
        message: target.acceptsIssues ? message : "This repository does not accept issues." })
    } catch (error) {
      if (current === generation) set({ phase: "unavailable", message: error instanceof Error ? error.message : "Could not read the repository." })
    }
  }
  async function apply(receipt: FindingIssueReceipt) {
    if (receipt.status === "Opened") return opened(receipt)
    if (receipt.status === "Rejected") {
      followedOperationKey = null
      remember(null)
      return loadTarget(receipt.message ?? "GitHub refused the issue. Review the destination and try again.")
    }
    followedOperationKey = receipt.operationKey
    if (attempt && receipt.operationKey !== attempt.operationKey) remember(null)
    set({ phase: "uncertain", repositoryUrl: receipt.repositoryUrl ?? state.target?.webUrl ?? state.repositoryUrl,
      message: receipt.message ?? unknown })
  }
  function cancelHistoryRead() {
    historyRead?.abort()
    historyRead = undefined
  }
  async function readHistory() {
    cancelHistoryRead()
    const controller = new AbortController()
    historyRead = controller
    try {
      return await source.readAttempts(source.findingId, controller.signal)
    } finally {
      if (historyRead === controller) historyRead = undefined
    }
  }
  async function reloadIssueHistory() {
    const current = ++generation
    set({ phase: "loading", message: "" })
    try {
      const receipts = await readHistory()
      if (current === generation) await start(receipts)
    } catch {
      if (current === generation) set({ phase: "unavailable", message: "Issue history is unavailable. Try again before opening an issue." })
    }
  }
  async function start(receipts: readonly FindingIssueReceipt[], historyUnavailable = false) {
    const success = receipts.find(receipt => receipt.status === "Opened")
    if (success) return opened(success)
    const pending = receipts.find(receipt => receipt.status === "Uncertain")
    if (pending) await apply(pending)
    if (!attempt && !followedOperationKey) return historyUnavailable ? reloadIssueHistory() : loadTarget()
    if (attempt) set({ phase: "uncertain", title: attempt.title, body: attempt.body, ...(pending ? {} : { message: unknown }) })
    else if (!pending) set({ phase: "uncertain", message: unknown })
    await check()
    if (state.phase === "uncertain" && !state.target && !state.repositoryUrl) {
      const current = generation
      try {
        const target = await source.readTarget(source.findingId)
        if (current === generation && state.phase === "uncertain") set({ target })
      } catch { /* The receipt can still be checked while the provider is unavailable. */ }
    }
  }
  async function check() {
    const operationKey = followedOperationKey ?? attempt?.operationKey
    if (!operationKey || state.phase !== "uncertain") return
    const current = ++generation
    checkedWithoutClaim = false
    set({ phase: "loading", message: "Checking the recorded attempt..." })
    try {
      const receipts = await readHistory()
      if (current !== generation) return
      const receipt = receipts.find(item => item.status === "Opened")
        ?? receipts.find(item => item.status === "Uncertain")
        ?? receipts.find(item => item.operationKey === operationKey)
      if (receipt) return apply(receipt)
      checkedWithoutClaim = attempt !== null && followedOperationKey === null
      const message = checkedWithoutClaim
        ? "No receipt is available yet. You can retry this exact attempt."
        : "No receipt is available yet. Check the recorded attempt again or inspect the repository."
      set({ phase: "uncertain", message })
    } catch {
      if (current === generation) set({ phase: "uncertain", message: unknown })
    }
  }
  function canSubmit() {
    return state.phase === "draft" && state.target && !findingIssueTitleError(state.title) && !findingIssueBodyError(state.body)
      && (state.target.visibility !== "Public" || state.confirmed)
  }
  async function submit() {
    if (!canSubmit() || !state.target) return
    const { title, body } = state
    const confirmedVisibility = state.target.visibility
    const operationKey = crypto.randomUUID()
    const command = { findingId: source.findingId, revisionId: source.content.id, title, body, confirmedVisibility, operationKey }
    followedOperationKey = null
    remember(command)
    await publish(command)
  }
  function canRetry() {
    return state.phase === "uncertain" && attempt !== null && checkedWithoutClaim && followedOperationKey === null
  }
  async function retry() {
    if (attempt && canRetry()) await publish(attempt, true)
  }
  async function publish(command: OpenFindingIssue, retrying = false) {
    checkedWithoutClaim = false
    set({ phase: "sending", message: "" })
    try {
      await apply(await source.publish(command))
    } catch (error) {
      if (error instanceof ReviewWriteRejected) {
        try {
          const receipts = await source.readAttempts(source.findingId)
          const existing = receipts.find(receipt => receipt.status === "Opened")
          if (existing) return opened(existing)
          const pending = receipts.find(receipt => receipt.status === "Uncertain")
          if (pending) return apply(pending)
          if (retrying) {
            const terminal = receipts.find(receipt => receipt.operationKey === command.operationKey && receipt.status === "Rejected")
            if (terminal) return apply(terminal)
          }
        } catch { /* A refused retry cannot settle an earlier submission. */ }
        if (retrying) {
          set({ phase: "uncertain", message: unknown })
          return
        }
        remember(null)
        await loadTarget(error.message)
        return
      }
      set({ phase: "uncertain", message: unknown })
    }
  }
  return { subscribe(listener: () => void) { listeners.add(listener); return () => { listeners.delete(listener) } },
    snapshot: () => state, canSubmit, canRetry, start, check, retry, submit,
    edit(next: Partial<Pick<State, "title" | "body" | "confirmed">>) { if (state.phase === "draft") set(next) },
    cancelHistoryRead,
    close() {
      if (state.phase === "sending") return
      generation++
      cancelHistoryRead()
      set({ phase: "closed" })
    },
  }
}
