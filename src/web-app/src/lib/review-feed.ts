import type { ReviewGateway } from "./review-gateway.ts"
import type { FlagDecisionReceipt, FlagVerdict } from "./review-contracts.ts"
import { createReviewQueries } from "./review-queries.ts"
import { createReviewState } from "./review-state.ts"


export class ReviewDecisionConflict extends Error {
  constructor() { super("flag_decision_conflict") }
}

export function createReviewFeed(gateway: ReviewGateway) {
  const state = createReviewState()
  const queries = createReviewQueries(gateway, state)
  const pending = new Map<string, { verdict: FlagVerdict; promise: Promise<FlagDecisionReceipt> }>()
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
    start: () => { pending.clear(); return queries.start() },
    dispose: queries.dispose,
    refresh: () => queries.refresh("user"),
    loadMore: queries.loadMore,
    readDetail: queries.readDetail,
    selectFinding: queries.selectFinding,
    decideFlag,
    getSnapshot: state.getSnapshot,
    subscribe: state.subscribe,
  }
}
