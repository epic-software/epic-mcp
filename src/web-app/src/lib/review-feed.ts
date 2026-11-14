import type { ReviewGateway } from "./review-gateway.ts"
import type { FindingCommentReceipt, PostFindingComment, FlagDecisionReceipt, FlagVerdict } from "./review-contracts.ts"
import { createReviewQueries } from "./review-queries.ts"
import { createReviewState } from "./review-state.ts"


export class ReviewDecisionConflict extends Error {
  constructor() { super("flag_decision_conflict") }
}

export function createReviewFeed(gateway: ReviewGateway) {
  const state = createReviewState()
  const queries = createReviewQueries(gateway, state)
  const pending = new Map<string, { verdict: FlagVerdict; promise: Promise<FlagDecisionReceipt> }>()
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
  async function decideFlag(id: string, verdict: FlagVerdict): Promise<FlagDecisionReceipt> {
    const signal = queries.requireSession()
    const retained = state.getSnapshot().decisions[id]
      ?? state.getSnapshot().snapshot.flags.items.find(flag => flag.id === id)?.decision
    if (retained) {
      if (retained.verdict !== verdict) throw new ReviewDecisionConflict()
      return { ...retained }
    }
    const existing = pending.get(id)
    if (existing) {
      if (existing.verdict !== verdict) throw new ReviewDecisionConflict()
      return existing.promise
    }
    queries.invalidatePage()
    state.overview("ready")
    const promise = gateway.decideFlag(id, verdict, signal).then(receipt => {
      if (queries.isCurrent(signal)) {
        state.decided(receipt)
        void queries.refresh("decision")
      }
      return receipt
    }).finally(() => { if (pending.get(id)?.promise === promise) pending.delete(id) })
    pending.set(id, { verdict, promise })
    return promise
  }
  return {
    start: () => { pending.clear(); pendingComments.clear(); return queries.start() },
    dispose: queries.dispose,
    refresh: () => queries.refresh("user"),
    loadMore: queries.loadMore,
    readDetail: queries.readDetail,
    selectFinding: queries.selectFinding,
    decideFlag,
    postFindingComment,
    getSnapshot: state.getSnapshot,
    subscribe: state.subscribe,
  }
}
