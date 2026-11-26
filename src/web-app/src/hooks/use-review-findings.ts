import { useEffect, useMemo, useSyncExternalStore } from "react"
import type { ReviewGateway } from "@/lib/review-gateway"
import { projectReviews } from "@/lib/review-projection"
import { createReviewFeed } from "@/lib/review-feed"

export function useReviewFindings(gateway: ReviewGateway, enabled: boolean, findingId?: string | null) {
  const feed = useMemo(() => createReviewFeed(gateway), [gateway])
  const state = useSyncExternalStore(feed.subscribe, feed.getSnapshot)

  useEffect(() => {
    if (enabled) void feed.start()
    return feed.dispose
  }, [enabled, feed])

  useEffect(() => {
    if (enabled) void feed.selectFinding(findingId ?? null)
  }, [enabled, findingId, feed])

  const model = useMemo(() => projectReviews(state.snapshot.findings.items, state.snapshot.flags.items,
    Object.values(state.findingDetails), Object.values(state.flagDetails)), [state.snapshot, state.findingDetails, state.flagDetails])
  return {
    model,
    loading: state.overview.status === "loading" || state.selectedFinding.status === "loading",
    loadError: state.overview.status === "failed" || state.selectedFinding.status === "failed",
    refreshFailedAfterDecision: state.overview.failure === "after-decision",
    decisionAttempts: state.decisionAttempts,
    refresh: feed.refresh, decideFlag: feed.decideFlag, readDetail: feed.readDetail, postComment: feed.postFindingComment,
    readIssueTarget: feed.readFindingIssueTarget, openIssue: feed.openFindingIssue, readIssueAttempts: feed.readIssueAttempts,
    hasMore: state.snapshot.findings.nextCursor !== null || state.snapshot.flags.nextCursor !== null,
    loadMore: feed.loadMore,
  }
}
