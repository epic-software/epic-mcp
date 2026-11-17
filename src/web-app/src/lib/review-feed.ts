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
  const pendingComments = new Map<string, { command: string; promise: Promise<FindingCommentReceipt> }>()
  async function postFindingComment(command: PostFindingComment): Promise<FindingCommentReceipt> {
    const signal = queries.requireSession()
    const fingerprint = JSON.stringify(command)
    const existing = pendingComments.get(command.operationKey)
    if (existing) {
      if (existing.command !== fingerprint) throw new Error("The comment operation key belongs to different text or placement.")
      return existing.promise
    }
    const promise = gateway.postFindingComment(structuredClone(command), signal).then(receipt => {
      if (queries.isCurrent(signal)) state.commented(receipt)
      return receipt
    }).finally(() => { if (pendingComments.get(command.operationKey)?.promise === promise) pendingComments.delete(command.operationKey) })
    pendingComments.set(command.operationKey, { command: fingerprint, promise })
    return promise
  }
  const pendingIssues = new Map<string, { command: string; promise: Promise<FindingIssueReceipt> }>()
  async function readFindingIssueTarget(findingId: string): Promise<FindingIssueTarget> {
    return gateway.readFindingIssueTarget(findingId, queries.requireSession())
  }
  async function openFindingIssue(command: OpenFindingIssue): Promise<FindingIssueReceipt> {
    const signal = queries.requireSession()
    const fingerprint = JSON.stringify(command)
    const existing = pendingIssues.get(command.operationKey)
    if (existing) {
      if (existing.command !== fingerprint) throw new Error("The issue operation key belongs to a different issue.")
      return existing.promise
    }
    const promise = gateway.openFindingIssue(structuredClone(command), signal).then(receipt => {
      if (queries.isCurrent(signal)) state.issueOpened(receipt)
      return receipt
    }).finally(() => { if (pendingIssues.get(command.operationKey)?.promise === promise) pendingIssues.delete(command.operationKey) })
    pendingIssues.set(command.operationKey, { command: fingerprint, promise })
    return promise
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
      if (queries.isCurrent(signal) && error instanceof ReviewDecisionRejected) state.rejected(id)
      throw error
    }).finally(() => { if (pending.get(id)?.promise === promise) pending.delete(id) })
    pending.set(id, { verdict, expectedRevisionId, promise })
    return promise
  }
  return {
    start: () => { pending.clear(); pendingComments.clear(); pendingIssues.clear(); return queries.start() },
    dispose: queries.dispose,
    refresh: () => queries.refresh("user"),
    loadMore: queries.loadMore,
    readDetail: queries.readDetail,
    selectFinding: queries.selectFinding,
    decideFlag,
    postFindingComment,
    readFindingIssueTarget,
    openFindingIssue,
    getSnapshot: state.getSnapshot,
    subscribe: state.subscribe,
  }
}
