import type { FindingCommentReceipt, PostFindingComment, FlagVerdict, FlagDecisionReceipt, FlagDecisionAttempts } from "@/lib/review-contracts"
import type { Dispatch, SetStateAction } from "react"
import { ChevronLeft, ChevronRight } from "lucide-react"

import { FlagDetailPage } from "@/components/flag-detail-page"
import { FindingDetailPage } from "@/components/finding-detail-page"
import type { FindingIssueActions } from "@/components/finding-issue-dialog"
import { FindingsPage } from "@/components/findings-page"
import { Button } from "@/components/ui/button"
import type { ReadStatus } from "@/lib/review-state"
import { findingHref, flagHref, reviewRows, type parseReviewRoute } from "@/lib/finding-navigation"
import type {
  FindingDetailViewModel,
  ReviewCollection,
  ReviewFilters,
  ReviewGrouping,
  ReviewRowViewModel,
  ReviewWorkspaceViewModel,
} from "@/viewmodels/findings"

export function ReviewDetailNavigation({ kind, id, ids }: { kind: "Finding" | "Flag"; id: string; ids: readonly string[] }) {
  const label = kind.toLowerCase()
  const href = kind === "Flag" ? flagHref : findingHref
  const position = ids.indexOf(id)
  if (position < 0) return null
  return (
    <nav aria-label={kind + " navigation"} className="flex shrink-0 items-center gap-1.5 sm:gap-2">
      <Button size="icon-sm" variant="outline" aria-label={"Previous " + label} disabled={position <= 0}
        onClick={() => { window.location.hash = href(ids[position - 1]) }}>
        <ChevronLeft aria-hidden="true" />
      </Button>
      <span className="text-xs tabular-nums whitespace-nowrap text-muted-foreground">
        {`${position + 1} of ${ids.length}`}
      </span>
      <Button size="icon-sm" variant="outline" aria-label={"Next " + label}
        disabled={position >= ids.length - 1}
        onClick={() => { window.location.hash = href(ids[position + 1]) }}>
        <ChevronRight aria-hidden="true" />
      </Button>
    </nav>
  )
}

export function ReviewPage({
  route,
  finding,
  flag,
  detailStatus,
  onRetryDetail,
  collection,
  model,
  overviewLoading,
  loadError,
  refreshFailedAfterDecision,
  onRefresh,
  filters,
  setFilters,
  grouping,
  setGrouping,
  onDecideFlag,
  onReadDetail,
  hasMore,
  onLoadMore,
  openLink,
  onPostComment,
  decisionAttempts,
}: {
  route: ReturnType<typeof parseReviewRoute>
  finding?: { detail: FindingDetailViewModel; issueActions: Omit<FindingIssueActions, "receipts"> }
  flag: ReviewRowViewModel | null
  detailStatus: ReadStatus
  onRetryDetail: () => Promise<void>
  collection: ReviewCollection
  model: ReviewWorkspaceViewModel
  overviewLoading: boolean
  loadError: boolean
  refreshFailedAfterDecision: boolean
  onRefresh: () => Promise<unknown>
  filters: ReviewFilters
  setFilters: Dispatch<SetStateAction<ReviewFilters>>
  grouping: ReviewGrouping
  setGrouping: (grouping: ReviewGrouping) => void
  onDecideFlag: (id: string, verdict: FlagVerdict, expectedRevisionId: string) => Promise<FlagDecisionReceipt>
  onReadDetail: (kind: "Finding", id: string, signal?: AbortSignal) => Promise<void>
  hasMore: boolean
  onLoadMore: () => Promise<unknown>
  openLink: (url: string) => Promise<void>
  onPostComment: (command: PostFindingComment) => Promise<FindingCommentReceipt>
  decisionAttempts: FlagDecisionAttempts
}) {
  const detail = finding?.detail
  const detailRow = detail ? reviewRows(model, model.archivedFindingIds.includes(detail.finding.id) ? "archive" : "findings").find(row => row.kind === "Finding" && row.id === detail.finding.id) : undefined
  const record = route?.record
  return (
    <>
      {(record?.kind === "Flag" || loadError || refreshFailedAfterDecision) && <div className="space-y-2 px-6 pt-4">
        {(loadError || refreshFailedAfterDecision) && <p role="alert">{refreshFailedAfterDecision
          ? "The Flag decision was saved. Could not refresh reviews. Refresh the list to load the latest Findings."
          : "Could not load the review list."}</p>}
        <Button variant="outline" disabled={overviewLoading} onClick={() => void onRefresh()}>Refresh reviews</Button>
      </div>}
      <div hidden={!route || Boolean(record)} className="min-w-0">
        <FindingsPage
          model={model}
          collection={collection}
          filters={filters}
          setFilters={setFilters}
          grouping={grouping}
          setGrouping={setGrouping}
          onReadDetail={onReadDetail}
          openLink={openLink}
          onPostComment={onPostComment}
        />
        {hasMore && <div className="px-6 pb-6"><p className="mb-2 text-xs text-muted-foreground">Filters apply to loaded reviews.</p><Button disabled={overviewLoading} onClick={() => void onLoadMore()}>Load more reviews</Button></div>}
      </div>
      {record && detailStatus === "failed" && <div className="space-y-2 px-6 pt-4">
        <p role="alert">Could not load this {record.kind}.</p>
        <Button variant="outline" onClick={() => void onRetryDetail()}>Retry loading {record.kind}</Button>
      </div>}
      {finding && detailRow && <FindingDetailPage key={finding.detail.finding.id} detail={finding.detail} openLink={openLink}
        receipts={detailRow.issuePublications ?? []} {...finding.issueActions} />}
      {flag && <FlagDetailPage key={flag.id} flag={flag} detailStatus={detailStatus}
        attempt={decisionAttempts[flag.id]} onDecide={onDecideFlag} openLink={openLink} />}
      {record && !detail && !flag && detailStatus === "loading" && <p role="status" className="p-6">Loading {record.kind}...</p>}
      {!route && <div className="p-6"><h1 className="text-xl font-semibold">Review page not found</h1></div>}
    </>
  )
}
