import { navigateHash } from "@epic/web-ui/router"
import { useModelContext } from "@epic/web-ui/components/model-context"
import { workspacePageContext } from "./model-context"
import type { FindingCommentReceipt, PostFindingComment, FlagVerdict, FlagDecisionReceipt, FlagDecisionAttempts } from "./review-contracts"
import { useContext, type Dispatch, type SetStateAction } from "react"
import { PageNavigation } from "@epic/web-ui/chrome/leave-guard"
import { ChevronLeft, ChevronRight } from "lucide-react"

import { FlagDetailPage } from "./flag-detail-page"
import { FindingDetailPage } from "./finding-detail-page"
import type { FindingIssueActions } from "./finding-issue-dialog"
import type { CommentAttempt } from "./comment-attempt"
import { FindingsPage } from "./findings-page"
import { Button } from "@epic/web-ui/components/button"
import type { ReviewLocation } from "./routes"
import type { ReadStatus } from "./review-state"
import { findingHref, flagHref, reviewRows } from "./finding-navigation"
import type {
  FindingDetailViewModel,
  ReviewCollection,
  ReviewFilters,
  ReviewGrouping,
  ReviewRowViewModel,
  ReviewWorkspaceViewModel,
} from "./findings"

export function ReviewDetailNavigation({ kind, id, ids, fromArchive }: { kind: "Finding" | "Flag"; id: string; ids: readonly string[]; fromArchive: boolean }) {
  const navigate = useContext(PageNavigation) ?? navigateHash
  const label = kind.toLowerCase()
  const href = (recordId: string) => kind === "Flag" ? flagHref(recordId) : findingHref(recordId, fromArchive)
  const position = ids.indexOf(id)
  if (position < 0) return null
  return (
    <nav aria-label={kind + " navigation"} className="flex shrink-0 items-center gap-1.5 sm:gap-2">
      <Button size="icon-sm" variant="outline" aria-label={"Previous " + label} disabled={position <= 0}
        onClick={() => { navigate(href(ids[position - 1])) }}>
        <ChevronLeft aria-hidden="true" />
      </Button>
      <span className="text-xs tabular-nums whitespace-nowrap text-muted-foreground">
        {`${position + 1} of ${ids.length}`}
      </span>
      <Button size="icon-sm" variant="outline" aria-label={"Next " + label}
        disabled={position >= ids.length - 1}
        onClick={() => { navigate(href(ids[position + 1])) }}>
        <ChevronRight aria-hidden="true" />
      </Button>
    </nav>
  )
}

/** The review feed as this page reads it. The result of `useReviewFindings` satisfies it. */
export interface ReviewPageFeed {
  model: ReviewWorkspaceViewModel
  detailStatus: ReadStatus
  overviewLoading: boolean
  loadError: boolean
  refreshFailedAfterDecision: boolean
  hasMore: boolean
  decisionAttempts: FlagDecisionAttempts
  refresh: () => Promise<unknown>
  loadMore: () => Promise<unknown>
  retryDetail: () => Promise<void>
  readDetail: (kind: "Finding", id: string, signal?: AbortSignal) => Promise<FindingCommentReceipt[] | undefined>
  decideFlag: (id: string, verdict: FlagVerdict, expectedRevisionId: string) => Promise<FlagDecisionReceipt>
  postComment: (command: PostFindingComment) => Promise<FindingCommentReceipt>
  readIssueTarget: FindingIssueActions["onReadIssueTarget"]
  openIssue: FindingIssueActions["onOpenIssue"]
  readIssueAttempts: FindingIssueActions["onReadIssueAttempts"]
}

/** The filter and grouping state of the review list. It outlives a visit to a detail page. */
export interface ReviewListView {
  filters: ReviewFilters
  setFilters: Dispatch<SetStateAction<ReviewFilters>>
  grouping: ReviewGrouping
  setGrouping: (grouping: ReviewGrouping) => void
}

type CommentState = [Map<string, CommentAttempt>, Dispatch<SetStateAction<Map<string, CommentAttempt>>>]

export function ReviewPage({ route, collection, feed, listView, finding, flag, openLink, commentState }: {
  commentState: CommentState
  route: Extract<ReviewLocation, { page: "review" }>
  collection: ReviewCollection
  feed: ReviewPageFeed
  listView: ReviewListView
  finding?: FindingDetailViewModel | null
  flag: ReviewRowViewModel | null
  openLink: (url: string) => Promise<void>
}) {
  const { model, detailStatus, overviewLoading, loadError, refreshFailedAfterDecision } = feed
  const detailRow = finding ? reviewRows(model, model.archivedFindingIds.includes(finding.finding.id) ? "archive" : "findings").find(row => row.kind === "Finding" && row.id === finding.finding.id) : undefined
  const record = route.record
  useModelContext("page", workspacePageContext({ pageId: "review", collection, record, finding, flag }))
  return (
    <>
      {(record?.kind === "Flag" || loadError || refreshFailedAfterDecision) && <div className="space-y-2 px-6 pt-4">
        {(loadError || refreshFailedAfterDecision) && <p role="alert">{refreshFailedAfterDecision
          ? "The Flag decision was saved. Could not refresh reviews. Refresh the list to load the latest Findings."
          : "Could not load the review list."}</p>}
        <Button variant="outline" disabled={overviewLoading} onClick={() => void feed.refresh()}>Refresh reviews</Button>
      </div>}
      <div hidden={Boolean(record)} className="min-w-0">
        <FindingsPage
          model={model}
          commentState={commentState} guardComments={!record}
          collection={collection}
          {...listView}
          onReadDetail={feed.readDetail}
          openLink={openLink}
          onPostComment={feed.postComment}
        />
        {feed.hasMore && <div className="px-6 pb-6"><p className="mb-2 text-xs text-muted-foreground">Filters apply to loaded reviews.</p><Button disabled={overviewLoading} onClick={() => void feed.loadMore()}>Load more reviews</Button></div>}
      </div>
      {record && detailStatus === "failed" && <div className="space-y-2 px-6 pt-4">
        <p role="alert">Could not load this {record.kind}.</p>
        <Button variant="outline" onClick={() => void feed.retryDetail()}>Retry loading {record.kind}</Button>
      </div>}
      {finding && detailRow && <FindingDetailPage key={finding.finding.id} detail={finding} openLink={openLink}
        receipts={detailRow.issuePublications ?? []} onReadIssueTarget={feed.readIssueTarget}
        onOpenIssue={feed.openIssue} onReadIssueAttempts={feed.readIssueAttempts} />}
      {flag && <FlagDetailPage key={flag.id} flag={flag} detailStatus={detailStatus}
        attempt={feed.decisionAttempts[flag.id]} onDecide={feed.decideFlag} openLink={openLink} fromArchive={collection === "archive"} />}
      {record && !finding && !flag && detailStatus === "loading" && <p role="status" className="p-6">Loading {record.kind}...</p>}
    </>
  )
}
