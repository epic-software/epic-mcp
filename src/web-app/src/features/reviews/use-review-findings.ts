import { useEffect, useMemo, useSyncExternalStore } from "react"
import type { ReviewRecord } from "./review-contracts"
import type { ReviewGateway } from "./review-gateway"
import { projectReviews } from "./review-projection"
import { createReviewFeed } from "./review-feed"

export function useReviewFindings(gateway: ReviewGateway, enabled: boolean, record?: ReviewRecord | null) {
  const feed = useMemo(() => createReviewFeed(gateway), [gateway])
  const state = useSyncExternalStore(feed.subscribe, feed.getSnapshot)

  useEffect(() => {
    if (enabled) void feed.start()
    return feed.dispose
  }, [enabled, feed])

  const id = record?.id
  const kind = record?.kind
  useEffect(() => {
    if (enabled) void feed.selectDetail(id && kind ? { id, kind } : null)
  }, [enabled, id, kind, feed])

  const model = useMemo(() => projectReviews(state.snapshot.findings.items, state.snapshot.flags.items,
    Object.values(state.findingDetails), Object.values(state.flagDetails)), [state.snapshot, state.findingDetails, state.flagDetails])
  const detailStatus = !record ? "idle" : state.selectedDetail.record?.id === id && state.selectedDetail.record?.kind === kind
    ? state.selectedDetail.status : "loading"
  return {
    model, visit: state.visit, beginVisit: feed.beginVisit, clearVisit: feed.clearVisit,
    detailStatus,
    overviewLoading: state.overview.status === "loading",
    loadError: state.overview.status === "failed",
    refreshFailedAfterDecision: state.overview.failure === "after-decision",
    decisionAttempts: state.decisionAttempts,
    retryDetail: () => {
      const selected = feed.getSnapshot().selectedDetail.record
      return record && selected?.kind === record.kind && selected.id === record.id
        ? feed.selectDetail(record) : Promise.resolve()
    },
    refresh: feed.refresh, decideFlag: feed.decideFlag, readDetail: feed.readDetail, postComment: feed.postFindingComment,
    readIssueTarget: feed.readFindingIssueTarget, openIssue: feed.openFindingIssue, readIssueAttempts: feed.readIssueAttempts,
    hasMore: state.snapshot.findings.nextCursor !== null || state.snapshot.flags.nextCursor !== null,
    loadMore: feed.loadMore,
  }
}
