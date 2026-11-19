import type { FindingCommentReceipt, FindingIssueReceipt, FindingIssueTarget, OpenFindingIssue, PostFindingComment, FlagVerdict, FlagDecisionReceipt, FlagDecisionAttempts } from "@/lib/review-contracts"
import type { Dispatch, SetStateAction } from "react"
import { ChevronLeft, ChevronRight } from "lucide-react"

import { FindingDetailPage } from "@/components/finding-detail-page"
import { FindingsPage } from "@/components/findings-page"
import { Button } from "@/components/ui/button"
import { findingHref, reviewRows, type parseReviewRoute } from "@/lib/finding-navigation"
import type {
  FindingDetailViewModel,
  ReviewCollection,
  ReviewFilters,
  ReviewWorkspaceViewModel,
} from "@/viewmodels/findings"

export function FindingNavigation({ id, findingIds }: { id: string; findingIds: readonly string[] }) {
  const position = findingIds.indexOf(id)
  return (
    <nav aria-label="Finding navigation" className="flex shrink-0 items-center gap-1.5 sm:gap-2">
      <Button size="icon-sm" variant="outline" aria-label="Previous finding" disabled={position <= 0}
        onClick={() => { window.location.hash = findingHref(findingIds[position - 1]) }}>
        <ChevronLeft aria-hidden="true" />
      </Button>
      <span className="text-xs tabular-nums whitespace-nowrap text-muted-foreground">
        {position < 0 ? "Archived finding" : `${position + 1} of ${findingIds.length}`}
      </span>
      <Button size="icon-sm" variant="outline" aria-label="Next finding"
        disabled={position < 0 || position >= findingIds.length - 1}
        onClick={() => { window.location.hash = findingHref(findingIds[position + 1]) }}>
        <ChevronRight aria-hidden="true" />
      </Button>
    </nav>
  )
}

export function ReviewPage({
  route,
  detail,
  collection,
  model,
  loading,
  loadError,
  refreshFailedAfterDecision,
  onRefresh,
  filters,
  setFilters,
  onDecideFlag,
  onReadDetail,
  hasMore,
  onLoadMore,
  openLink,
  onPostComment,
  onReadIssueTarget,
  onOpenIssue,
  onReadIssueAttempts,
  decisionAttempts,
}: {
  route: ReturnType<typeof parseReviewRoute>
  detail: FindingDetailViewModel | null
  collection: ReviewCollection
  model: ReviewWorkspaceViewModel
  loading: boolean
  loadError: boolean
  refreshFailedAfterDecision: boolean
  onRefresh: () => Promise<unknown>
  filters: ReviewFilters
  setFilters: Dispatch<SetStateAction<ReviewFilters>>
  onDecideFlag: (id: string, verdict: FlagVerdict, expectedRevisionId: string) => Promise<FlagDecisionReceipt>
  onReadDetail: (kind: "Finding" | "Flag", id: string, signal?: AbortSignal) => Promise<void>
  hasMore: boolean
  onLoadMore: () => Promise<unknown>
  openLink: (url: string) => Promise<void>
  onPostComment: (command: PostFindingComment) => Promise<FindingCommentReceipt>
  onReadIssueTarget: (findingId: string) => Promise<FindingIssueTarget>
  onOpenIssue: (command: OpenFindingIssue) => Promise<FindingIssueReceipt>
  onReadIssueAttempts: (id: string) => Promise<readonly FindingIssueReceipt[]>
  decisionAttempts: FlagDecisionAttempts
}) {
  const detailRow = detail ? reviewRows(model, model.archivedFindingIds.includes(detail.finding.id) ? "archive" : "findings").find(row => row.kind === "Finding" && row.id === detail.finding.id) : undefined
  return (
    <>
      {(loadError || refreshFailedAfterDecision) && <div className="space-y-2 px-6 pt-4">
        <p role="alert">{refreshFailedAfterDecision
          ? "The Flag decision was saved. Could not refresh reviews. Refresh the list to load the latest Findings."
          : "Could not load persisted Findings."}</p>
        <Button variant="outline" disabled={loading} onClick={() => void onRefresh()}>Refresh reviews</Button>
      </div>}
      <div hidden={!route || Boolean(route.findingId)} className="min-w-0">
        <FindingsPage
          model={model}
          collection={collection}
          filters={filters}
          setFilters={setFilters}
          onDecideFlag={onDecideFlag}
          decisionAttempts={decisionAttempts}
          onReadDetail={onReadDetail}
          openLink={openLink}
          onPostComment={onPostComment}
        />
        {hasMore && <div className="px-6 pb-6"><p className="mb-2 text-xs text-muted-foreground">Filters apply to loaded reviews.</p><Button disabled={loading} onClick={() => void onLoadMore()}>Load more reviews</Button></div>}
      </div>
      {detail && detailRow ? (
        <FindingDetailPage key={detail.finding.id} detail={detail} openLink={openLink}
          receipts={detailRow.issuePublications ?? []} onReadIssueTarget={onReadIssueTarget} onOpenIssue={onOpenIssue} onReadIssueAttempts={onReadIssueAttempts} />
      ) : (
        route?.findingId && loading ? <p role="status" className="p-6">Loading Findings...</p> : (!route || route.findingId) && (
          <div className="space-y-4 p-6">
            <h1 className="text-xl font-semibold">
              {route ? "Finding not found" : "Review page not found"}
            </h1>
            <p className="text-sm text-muted-foreground">
              {route
                ? "This Finding is unavailable."
                : "This review destination does not exist."}
            </p>
          </div>
        )
      )}
    </>
  )
}
