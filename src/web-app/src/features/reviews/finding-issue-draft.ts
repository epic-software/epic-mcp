import { ReviewWriteRejected } from "./review-gateway.ts"
import type { ConcernContentRevisionViewModel } from "./findings.ts"
import { findingIssueTitle, findingIssueBody, findingIssueTitleError, findingIssueBodyError } from "./finding-issue.ts"
import type { FindingIssueConfirmation, FindingIssueTarget, FindingIssueReceipt, OpenFindingIssue } from "./review-contracts.ts"

type Phase = "closed" | "loading" | "unavailable" | "history-checked" | "draft" | "sending" | "uncertain" | "opened"
export interface IssueDraftSource {
  findingId: string
  content: ConcernContentRevisionViewModel
  readTarget(id: string, confirmation?: FindingIssueConfirmation): Promise<FindingIssueTarget>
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
const historyUnavailable = "Issue history is unavailable. Try again before opening an issue."

function activeReceipt(receipts: readonly FindingIssueReceipt[]) {
  return receipts.find(item => item.status === "Opened") ?? receipts.find(item => item.status === "Uncertain")
}

export function createFindingIssueDraft(source: IssueDraftSource) {
  let attempt = source.previous
  let followedOperationKey: string | null = null
  let checkedWithoutReceipt = false
  let retryFailed = false
  let generation = 0
  let historyRead: AbortController | undefined
  const listeners = new Set<() => void>()
  const suggested = { title: findingIssueTitle(source.content), body: findingIssueBody(source.content) }
  let state: State = { phase: "closed", target: null, repositoryUrl: null, ...suggested, confirmed: false, message: "", issue: null }
  function set(next: Partial<State>) {
    state = { ...state, ...next }
    for (const listener of listeners) listener()
  }
  function remember(command: OpenFindingIssue | null) {
    attempt = command
    source.remember(command)
  }
  function opened(receipt: FindingIssueReceipt) {
    followedOperationKey = null
    remember(null)
    set({ phase: "opened", issue: receipt.issue, title: suggested.title, body: suggested.body, confirmed: false, message: "" })
  }
  function targetRefusal(target: FindingIssueTarget, confirmed?: FindingIssueConfirmation) {
    if (confirmed && target.nativeRepositoryId !== confirmed.confirmedRepositoryId) return "Repository changed since this attempt."
    if (!target.acceptsIssues) return "This repository does not accept issues."
    return confirmed && target.visibility !== confirmed.confirmedVisibility ? "Repository visibility changed since this attempt." : null
  }
  async function loadTarget({ message = "", confirmation, recoverDraft = false }: {
    message?: string; confirmation?: FindingIssueConfirmation; recoverDraft?: boolean
  } = {}) {
    const failurePhase = confirmation || recoverDraft ? "uncertain" : "unavailable"
    const current = ++generation
    set({ phase: "loading", target: null, confirmed: false, message })
    try {
      const target = await source.readTarget(source.findingId, confirmation)
      if (current !== generation) return
      const refusal = targetRefusal(target, confirmation)
      if (confirmation) retryFailed = Boolean(refusal)
      if (recoverDraft && !refusal) remember(null)
      set({ target: refusal ? null : target, phase: refusal ? failurePhase : confirmation ? "uncertain" : "draft",
        message: refusal ?? message })
    } catch (error) {
      if (current !== generation) return
      if (confirmation) retryFailed = true
      set({ phase: failurePhase, message: error instanceof Error ? error.message : "Could not read the repository." })
    }
  }
  async function apply(receipt: FindingIssueReceipt, afterPublish = false) {
    if (receipt.status === "Opened") return opened(receipt)
    if (receipt.status === "Rejected") {
      followedOperationKey = null
      remember(null)
      if (!afterPublish) {
        set({ phase: "unavailable", target: null, message: receipt.message ?? "The attempt was refused. Close this dialog to start a new issue." })
        return
      }
      return loadTarget({ message: receipt.message ?? "GitHub refused the issue. Review the destination and try again." })
    }
    followedOperationKey = receipt.operationKey
    checkedWithoutReceipt = false
    set({ phase: "uncertain", target: null, repositoryUrl: receipt.repositoryUrl ?? state.target?.webUrl ?? state.repositoryUrl,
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
  async function reloadIssueHistory(recoverDraft = false) {
    const current = ++generation
    checkedWithoutReceipt = false
    set({ phase: "loading", message: "", target: null })
    try {
      const receipts = await readHistory()
      if (current !== generation) return
      const receipt = activeReceipt(receipts)
      if (receipt) return apply(receipt)
      if (!recoverDraft) set({ phase: "history-checked" })
      else {
        checkedWithoutReceipt = true
        await loadTarget({ recoverDraft: true })
      }
    } catch {
      if (current === generation) set({ phase: recoverDraft ? "uncertain" : "unavailable", message: historyUnavailable })
    }
  }
  async function start(receipts: readonly FindingIssueReceipt[], statusOnly = false) {
    checkedWithoutReceipt = false
    retryFailed = false
    const pending = activeReceipt(receipts)
    if (pending?.status === "Opened") return opened(pending)
    if (pending) await apply(pending)
    if (!attempt && !followedOperationKey) return statusOnly ? reloadIssueHistory() : loadTarget()
    if (attempt) set({ phase: "uncertain", target: null, title: attempt.title, body: attempt.body, message: unknown })
    else if (!pending) set({ phase: "uncertain", message: unknown })
    await check()
  }
  async function check() {
    const operationKey = followedOperationKey ?? attempt?.operationKey
    if (!operationKey || state.phase !== "uncertain") return
    const current = ++generation
    checkedWithoutReceipt = false
    set({ phase: "loading", message: "Checking the recorded attempt..." })
    try {
      const receipts = await readHistory()
      if (current !== generation) return
      const receipt = activeReceipt(receipts) ?? receipts.find(item => item.operationKey === operationKey)
      if (receipt) return apply(receipt)
      checkedWithoutReceipt = true
      const message = attempt && !attempt.confirmedRepositoryId
        ? "No receipt is available yet. This saved attempt has no verified repository ID."
        : "No receipt is available yet."
      set({ phase: "uncertain", message })
    } catch {
      if (current === generation) set({ phase: "uncertain", message: historyUnavailable })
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
    const confirmedRepositoryId = state.target.nativeRepositoryId
    const operationKey = crypto.randomUUID()
    const command = { findingId: source.findingId, revisionId: source.content.id, title, body, confirmedVisibility, confirmedRepositoryId, operationKey }
    followedOperationKey = null
    remember(command)
    await publish(command)
  }
  async function retry() {
    if (canRetry() && attempt) await publish(attempt, true)
  }
  function canRetry() {
    return state.phase === "uncertain" && !followedOperationKey && attempt !== null && Boolean(attempt.confirmedRepositoryId)
      && state.target !== null && !targetRefusal(state.target, attempt)
  }
  function canVerifyRetryTarget() {
    return state.phase === "uncertain" && !followedOperationKey && Boolean(attempt?.confirmedRepositoryId) && !canRetry()
  }
  async function verifyRetryTarget() {
    if (canVerifyRetryTarget() && attempt) await loadTarget({ confirmation: attempt })
  }
  function canStartNewDraft() {
    return state.phase === "uncertain" && !followedOperationKey && checkedWithoutReceipt && attempt !== null
      && (!attempt.confirmedRepositoryId || retryFailed)
  }
  async function startNewDraft() {
    if (canStartNewDraft()) await reloadIssueHistory(true)
  }
  async function publish(command: OpenFindingIssue, retrying = false) {
    checkedWithoutReceipt = false
    set({ phase: "sending", target: retrying ? null : state.target,
      repositoryUrl: state.target?.webUrl ?? state.repositoryUrl, message: "" })
    try {
      await apply(await source.publish(command), true)
    } catch (error) {
      if (error instanceof ReviewWriteRejected) {
        try {
          const receipts = await source.readAttempts(source.findingId)
          const pending = activeReceipt(receipts)
          if (pending) return apply(pending)
          if (retrying) {
            const terminal = receipts.find(receipt => receipt.operationKey === command.operationKey && receipt.status === "Rejected")
            if (terminal) return apply(terminal)
          }
        } catch { /* A refused retry cannot settle an earlier submission. */ }
        if (retrying) {
          retryFailed = true
          set({ phase: "uncertain", message: unknown })
          return
        }
        remember(null)
        await loadTarget({ message: error.message })
        return
      }
      set({ phase: "uncertain", message: unknown })
    }
  }
  return { subscribe(listener: () => void) { listeners.add(listener); return () => { listeners.delete(listener) } },
    snapshot: () => state, canSubmit, canRetry, canVerifyRetryTarget, canStartNewDraft,
    hasAttempt: () => attempt !== null || followedOperationKey !== null, start, check, verifyRetryTarget, retry, startNewDraft, submit,
    edit(next: Partial<Pick<State, "title" | "body" | "confirmed">>) { if (state.phase === "draft") set(next) },
    /** Whether the title, body or audience confirmation differ from the suggestion. */
    edited: () => state.title !== suggested.title || state.body !== suggested.body || state.confirmed,
    cancelHistoryRead,
    close() {
      if (state.phase === "sending") return
      generation++
      cancelHistoryRead()
      // The next form asks for the audience again, so only the title and body outlive a closed dialog.
      set({ phase: "closed", confirmed: false })
    },
  }
}
