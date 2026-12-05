import { ReviewDecisionRejected, type ReviewGateway } from "./review-gateway.ts"
import type { FindingCommentReceipt, FindingIssueReceipt, FindingIssueTarget, OpenFindingIssue, PostFindingComment, FlagDecisionReceipt, FlagVerdict } from "./review-contracts.ts"
import { createReviewQueries } from "./review-queries.ts"
import { createReviewState } from "./review-state.ts"


export class ReviewDecisionConflict extends Error {
  constructor() { super("flag_decision_conflict") }
}

export function createReviewFeed(gateway: ReviewGateway) {
  const state = createReviewState()
  const queries = createReviewQueries(gateway, state)
  const pending = new Map<string, { verdict: FlagVerdict; expectedRevisionId: string; promise: Promise<FlagDecisionReceipt> }>()
  function publication<C extends { operationKey: string }, R>(send: (command: C, signal: AbortSignal) => Promise<R>,
    record: (receipt: R) => void, conflict: string) {
    const pending = new Map<string, { fingerprint: string; promise: Promise<R> }>()
    async function publish(command: C) {
      const signal = queries.requireSession()
      const fingerprint = JSON.stringify(command)
      const existing = pending.get(command.operationKey)
      if (existing) {
        if (existing.fingerprint !== fingerprint) throw new Error(conflict)
        return existing.promise
      }
      const promise = send(structuredClone(command), signal).then(receipt => {
        if (queries.isCurrent(signal)) record(receipt)
        return receipt
      }).finally(() => {
        if (pending.get(command.operationKey)?.promise === promise) pending.delete(command.operationKey)
      })
      pending.set(command.operationKey, { fingerprint, promise })
      return promise
    }
    return { publish, clear: () => pending.clear() }
  }
  const comments = publication<PostFindingComment, FindingCommentReceipt>((command, signal) => gateway.postFindingComment(command, signal),
    state.commented, "The comment operation key belongs to different text or placement.")
  const issues = publication<OpenFindingIssue, FindingIssueReceipt>((command, signal) => gateway.openFindingIssue(command, signal),
    state.issueOpened, "The issue operation key belongs to a different issue.")
  async function readFindingIssueTarget(findingId: string): Promise<FindingIssueTarget> {
    return gateway.readFindingIssueTarget(findingId, queries.requireSession())
  }
  async function readIssueAttempts(findingId: string, callerSignal?: AbortSignal) {
    const session = queries.requireSession()
    const signal = callerSignal ? AbortSignal.any([session, callerSignal]) : session
    const readVersion = state.captureCommentRead()
    const observedRevision = () => {
      const current = state.getSnapshot()
      return {
        detail: current.findingDetails[findingId]?.currentRevision.id,
        summary: current.snapshot.findings.items.find(item => item.id === findingId)?.revision.id,
      }
    }
    const before = observedRevision()
    const detail = await gateway.readFindingDetail(findingId, signal)
    signal.throwIfAborted()
    const after = observedRevision()
    const revision = detail.currentRevision.id
    if ((after.detail && after.detail !== before.detail && after.detail !== revision) ||
        (after.summary && after.summary !== before.summary && after.summary !== revision)) {
      throw new DOMException("The Finding evidence changed. Check issue history again.", "AbortError")
    }
    if (queries.isCurrent(session)) state.finding(detail, readVersion)
    if (detail.publicationHistoryUnavailable?.issues) throw new Error("Issue history is unavailable.")
    return detail.issues
  }
  async function decideFlag(id: string, verdict: FlagVerdict, expectedRevisionId: string): Promise<FlagDecisionReceipt> {
    const signal = queries.requireSession()
    const current = state.getSnapshot()
    const summary = current.flagDetails[id]?.summary ?? current.snapshot.flags.items.find(flag => flag.id === id)
    const retained = current.decisions[id] ?? summary?.decision
    if (retained) {
      if (retained.verdict !== verdict || summary && summary.revision.id !== expectedRevisionId) throw new ReviewDecisionConflict()
      return { ...retained }
    }
    const attempt = state.getSnapshot().decisionAttempts[id]
    if (attempt && (attempt.verdict !== verdict || attempt.expectedRevisionId !== expectedRevisionId)) throw new ReviewDecisionConflict()
    const existing = pending.get(id)
    if (existing) {
      if (existing.verdict !== verdict || existing.expectedRevisionId !== expectedRevisionId) throw new ReviewDecisionConflict()
      return existing.promise
    }
    state.attempting(id, { verdict, expectedRevisionId })
    queries.invalidatePage()
    state.overview("ready")
    const promise = gateway.decideFlag(id, verdict, expectedRevisionId, signal).then(receipt => {
      if (queries.isCurrent(signal)) {
        state.decided(receipt)
        void queries.refresh("decision")
      }
      return receipt
    }).catch(error => {
      if (queries.isCurrent(signal) && error instanceof ReviewDecisionRejected) {
        void queries.reloadSelectedFlag(id)
        state.rejected(id)
      }
      throw error
    }).finally(() => { if (pending.get(id)?.promise === promise) pending.delete(id) })
    pending.set(id, { verdict, expectedRevisionId, promise })
    return promise
  }
  return {
    start: () => { pending.clear(); comments.clear(); issues.clear(); return queries.start() },
    dispose: queries.dispose,
    refresh: () => queries.refresh("user"),
    loadMore: queries.loadMore,
    readDetail: queries.readDetail,
    selectDetail: queries.selectDetail,
    decideFlag,
    postFindingComment: comments.publish,
    readFindingIssueTarget,
    openFindingIssue: issues.publish,
    readIssueAttempts,
    getSnapshot: state.getSnapshot,
    subscribe: state.subscribe,
  }
}
