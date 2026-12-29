import { createContext, useContext, useEffect, useMemo, useState, type ReactNode } from "react"
import { navigateHash } from "@epic/web-ui/router"
import { DraftGuard } from "@epic/web-ui/chrome/leave-guard"
import { Page } from "@epic/web-ui/chrome/page"
import type { AppBreadcrumb } from "@epic/web-ui/components/app-breadcrumbs"
import type { PageContext, WorkspaceIdentity } from "../../contracts/epic-module.ts"

import { resolveCommentAttempt, type CommentAttempt } from "./comment-attempt"
import { createReviewTools } from "./review-tools"
import { RepositoryReviews } from "./repository-reviews.tsx"
import { PullRequestDetailPage } from "./pull-request-detail.tsx"
import { pullRequestHref, pullRequestKey } from "./pull-request-detail"
import type { PullRequestSelection } from "./pull-request-loading"
import { FlagDecision, FlagDecisionMessages, useFlagDecision } from "./flag-decision"
import { ReviewDetailNavigation, ReviewPage } from "./review-page"
import { useReviewFindings } from "./use-review-findings"
import { collectionHref, emptyReviewFilters, findingDetail, flagDetail, listedRecordIds, reviewRepositoryName, reviewRows } from "./finding-navigation"
import { pullRequestsHref, reviewHref, type ReviewLocation } from "./routes"
import type { WorkspaceReviewGateway, ReviewWorktreeCommands } from "./review-gateway"
import type { ReviewCollection, ReviewGrouping } from "./findings"

type ReviewScopeProps = {
  hash: string; gateway: WorkspaceReviewGateway; worktrees?: ReviewWorktreeCommands; workspace?: WorkspaceIdentity; location?: ReviewLocation
  setWorkspaceDestination?: PageContext["setWorkspaceDestination"]
}

/** The Flag list that Previous and Next follow while the reviewer moves between Flag pages. */
type FlagVisit = { collection: ReviewCollection; ids: readonly string[] }

function useReviewState({ hash, location, gateway, workspace }: ReviewScopeProps) {
  const reviewRoute = location?.page === "review" ? location : undefined
  const review = useReviewFindings(gateway, Boolean(reviewRoute && workspace), reviewRoute?.record)
  const [pullRequestSelection, setPullRequestSelection] = useState<PullRequestSelection>()
  const pullRequestPage = location?.page === "pull-request"
  const [selectionPage, setSelectionPage] = useState(hash)
  if (selectionPage !== hash) {
    setSelectionPage(hash)
    if (!pullRequestPage && pullRequestSelection) setPullRequestSelection(undefined)
  }
  const commentState = useState(() => new Map<string, CommentAttempt>())
  const [reviewFilters, setReviewFilters] = useState(emptyReviewFilters)
  const [checkoutVisit, setCheckoutVisit] = useState<string>()
  if (reviewRoute?.checkout && checkoutVisit !== hash) {
    setCheckoutVisit(hash)
    setReviewFilters({ ...emptyReviewFilters, ...reviewRoute.checkout })
  } else if (!reviewRoute?.checkout && checkoutVisit !== undefined) {
    setCheckoutVisit(undefined)
  }
  const [reviewGrouping, setReviewGrouping] = useState<ReviewGrouping>("severity")
  const [flagVisit, setFlagVisit] = useState<FlagVisit>()
  const record = reviewRoute?.record
  const flag = record?.kind === "Flag" ? flagDetail(review.model, record.id) : null
  // The scope sees every page of the view, so a visit ends on any page that is not a Flag, and starts from the list
  // as it stands when a Flag page opens. A click that opens no page records nothing.
  if (record?.kind !== "Flag") {
    if (flagVisit) setFlagVisit(undefined)
  } else if (flag && !flagVisit) {
    // The visit keeps this order, so a verdict that moves the Flag to Archive leaves Previous and Next in place.
    const collection = flag.decision ? "archive" : "flags"
    const ids = listedRecordIds(reviewRows(review.model, collection), reviewFilters, reviewGrouping, "Flag")
    if (ids.length) setFlagVisit({ collection, ids })
  }
  return { review, commentState, pullRequestSelection, setPullRequestSelection, reviewFilters, setReviewFilters, reviewGrouping, setReviewGrouping,
    flagVisit: record?.kind === "Flag" ? flagVisit : undefined }
}

const ReviewScope = createContext<(ReviewScopeProps & { state: ReturnType<typeof useReviewState> }) | null>(null)

export function WorkspaceReviewScope({ context, hash, location, children }: { context: PageContext; hash: string; location: unknown; children: ReactNode }) {
  const { services, workspace, setWorkspaceDestination } = context
  const gateway = useMemo(() => createReviewTools(services.bridge, workspace?.id), [services.bridge, workspace?.id])
  return <ReviewProvider hash={hash} gateway={gateway} worktrees={gateway} workspace={workspace} location={location as ReviewLocation | undefined}
    setWorkspaceDestination={setWorkspaceDestination}>{children}</ReviewProvider>
}

export function ReviewProvider({ children, ...scope }: ReviewScopeProps & { children: ReactNode }) {
  const state = useReviewState(scope)
  const commentUnconfirmed = [...state.commentState[0].values()].some(attempt =>
    resolveCommentAttempt(attempt, state.review.model.commentPublications).unconfirmed !== null)
  return <ReviewScope.Provider value={{ ...scope, state }}>
    <DraftGuard boundary="workspace" label="Reviews comment" dirty={commentUnconfirmed} />
    {children}
  </ReviewScope.Provider>
}

type ReviewPageContext = Partial<Pick<PageContext, "section" | "checkoutDetails" | "holdWorkspaceSelection">>

export function ReviewsView(props: ReviewPageContext = {}) {
  const scope = useContext(ReviewScope)
  if (!scope?.location) throw new Error("Reviews requires a matched page in a Workspace scope.")
  return <ReviewContent {...scope} {...props} location={scope.location} />
}

function ReviewContent({ hash, gateway, worktrees, setWorkspaceDestination, state, location, section, checkoutDetails, holdWorkspaceSelection }: ReviewScopeProps & ReviewPageContext & {
  state: ReturnType<typeof useReviewState>
  location: ReviewLocation
}) {
  const { review, commentState, flagVisit, reviewFilters, setReviewFilters, reviewGrouping, setReviewGrouping, pullRequestSelection, setPullRequestSelection } = state
  const reviewRoute = location.page === "review" ? location : null
  const record = reviewRoute?.record
  const findingId = record?.kind === "Finding" ? record.id : null
  const detail = findingId ? findingDetail(review.model, findingId) : null
  const flag = record?.kind === "Flag" ? flagDetail(review.model, record.id) : null
  const defaultFlagCollection = flag?.decision ? "archive" : "flags"
  const reviewCollection = findingId && review.model.archivedFindingIds.includes(findingId) ? "archive"
    : flagVisit?.collection ?? (flag ? defaultFlagCollection : reviewRoute?.collection ?? "findings")
  const recordIds = flagVisit?.ids
    ?? (detail ? reviewRows(review.model, reviewCollection).filter(row => row.kind === "Finding").map(row => row.id) : [])
  useEffect(() => { if (record) setWorkspaceDestination?.(hash, collectionHref(reviewCollection)) }, [hash, record, reviewCollection, setWorkspaceDestination])
  const flagDecision = useFlagDecision(flag, review.detailStatus, flag ? review.decisionAttempts[flag.id] : undefined, review.decideFlag)

  const pullRequestRoute = location.page === "pull-request" ? location : null
  const selectedPullRequest = pullRequestRoute && pullRequestSelection?.repositoryId === pullRequestRoute.repositoryId
    && pullRequestKey(pullRequestSelection.summary.identity) === pullRequestKey(pullRequestRoute.identity) ? pullRequestSelection : undefined

  switch (location.page) {
    case "pull-request": {
      const reference = location.identity.reference.replace(/^number:/, "#").replace(/^external:/, "")
      const title = "Pull request " + reference
      return <Page title={title} crumbs={[{ title: "Pull requests", href: pullRequestsHref }, { title }]}>
        <PullRequestDetailPage key={hash} gateway={gateway} worktrees={worktrees} repositoryId={location.repositoryId}
          identity={location.identity} selection={selectedPullRequest}
          checkoutDetails={checkoutDetails} holdWorkspaceSelection={holdWorkspaceSelection} />
      </Page>
    }
    case "repositories": return <Page title="Pull requests" section={section}>
      <RepositoryReviews gateway={gateway} onOpenPullRequest={selection => {
        setPullRequestSelection(selection)
        navigateHash(pullRequestHref(selection.repositoryId, selection.summary.identity))
      }} />
    </Page>
    case "review": break
    default:
      location satisfies never
      return null
  }
  const collectionTitle = reviewCollection === "flags" ? "Flags" : reviewCollection === "archive" ? "Archive" : "Findings"
  const repositoryName = detail?.finding.owner.repositoryName ?? flag?.owner.repositoryName
    ?? reviewRepositoryName(reviewRows(review.model, reviewCollection), reviewFilters)
  const recordLabel = detail?.finding.displayId ?? flag?.displayId ?? record?.id
  const content = detail?.content ?? flag?.content
  const title = content ? recordLabel + ": " + content.title : recordLabel ?? collectionTitle
  const crumbs: AppBreadcrumb[] = [
    { title: repositoryName, href: reviewHref },
    { title: collectionTitle, href: recordLabel ? collectionHref(reviewCollection) : undefined },
    ...(recordLabel ? [{ title: recordLabel }] : []),
  ]
  const decision = flagDecision.flag && <FlagDecision decision={flagDecision} />
  const navigation = record && recordIds.length > 0
    && <ReviewDetailNavigation {...record} ids={recordIds} fromArchive={reviewCollection === "archive"} />
  return <Page title={title} crumbs={crumbs}
    actions={(decision || navigation) && <div className="flex min-w-0 flex-wrap items-center gap-x-4 gap-y-2">{decision}{navigation}</div>}>
    <ReviewPage commentState={commentState} route={location} collection={reviewCollection} feed={review}
      listView={{ filters: reviewFilters, setFilters: setReviewFilters, grouping: reviewGrouping, setGrouping: setReviewGrouping }}
      finding={detail} flag={flag} flagMessages={<FlagDecisionMessages decision={flagDecision} />} openLink={gateway.openExternalLink} />
  </Page>
}
