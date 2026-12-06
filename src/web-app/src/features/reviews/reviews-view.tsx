import { createContext, useContext, useEffect, useMemo, useState, type ReactNode } from "react"
import { navigateHash } from "@epic/web-ui/router"
import { Page } from "@epic/web-ui/chrome/page"
import type { AppBreadcrumb } from "@epic/web-ui/components/app-breadcrumbs"
import type { PageContext, WorkspaceIdentity } from "@epic/web-ui/contracts"

import { createReviewTools } from "./review-tools"
import { RepositoryReviews } from "./repository-reviews.tsx"
import { PullRequestDetailPage } from "./pull-request-detail.tsx"
import { pullRequestHref, pullRequestKey } from "./pull-request-detail"
import type { PullRequestSelection } from "./pull-request-loading"
import { ReviewDetailNavigation, ReviewPage } from "./review-page"
import { useReviewFindings } from "./use-review-findings"
import { collectionHref, emptyReviewFilters, findingDetail, flagDetail, listedRecordIds, parseReviewRoute, reviewRepositoryName, reviewRows } from "./finding-navigation"
import { repositoriesHref, reviewHref } from "./routes"
import type { WorkspaceReviewGateway } from "./review-gateway"
import type { ReviewCollection, ReviewGrouping } from "./findings"
import type { PullRequestIdentity, ReviewRecord } from "./review-contracts"

/** The Reviews page a route names, with its typed parameters. */
export type ReviewLocation =
  | { page: "repositories" }
  | { page: "pull-request"; repositoryId: string; identity: PullRequestIdentity }
  | { page: "review"; collection: ReviewCollection; record: ReviewRecord | null }

type ReviewScopeProps = {
  hash: string; gateway: WorkspaceReviewGateway; workspace?: WorkspaceIdentity; reviewsAvailable: boolean
  setWorkspaceDestination?: PageContext["setWorkspaceDestination"]
}

/** The Flag list that Previous and Next follow while the reviewer moves between Flag pages. */
type FlagVisit = { collection: ReviewCollection; ids: readonly string[] }

function useReviewState({ hash, gateway, workspace, reviewsAvailable }: ReviewScopeProps) {
  const reviewRoute = parseReviewRoute(hash)
  const review = useReviewFindings(gateway, Boolean(reviewRoute && reviewsAvailable && workspace), reviewRoute?.record)
  const [reviewFilters, setReviewFilters] = useState(emptyReviewFilters)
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
  return { review, reviewRoute, reviewFilters, setReviewFilters, reviewGrouping, setReviewGrouping,
    flagVisit: record?.kind === "Flag" ? flagVisit : undefined }
}

const ReviewScope = createContext<(ReviewScopeProps & { state: ReturnType<typeof useReviewState> }) | null>(null)

export function WorkspaceReviewScope({ context, hash, children }: { context: PageContext; hash: string; children: ReactNode }) {
  const { services, workspace, reviewsAvailable, setWorkspaceDestination } = context
  const gateway = useMemo(() => createReviewTools(services.bridge, workspace?.id, reviewsAvailable), [services.bridge, workspace?.id, reviewsAvailable])
  const scope = { hash, gateway, workspace, reviewsAvailable, setWorkspaceDestination }
  const state = useReviewState(scope)
  return <ReviewScope.Provider value={{ ...scope, state }}>{children}</ReviewScope.Provider>
}

export function ReviewsView({ location }: { location: ReviewLocation }) {
  const scope = useContext(ReviewScope)
  if (!scope) throw new Error("Reviews requires a Workspace scope.")
  return <ReviewContent {...scope} location={location} />
}

/** Renders a review collection or record without the shell, for page fixtures. */
export function ReviewSurface(scope: ReviewScopeProps) {
  const state = useReviewState(scope)
  const { reviewRoute } = state
  return reviewRoute ? <ReviewContent {...scope} state={state} location={{ page: "review", ...reviewRoute }} /> : <ReviewNotFound />
}

function ReviewNotFound() {
  return <Page title="Review page not found"><div className="p-6"><h1 className="text-xl font-semibold">Review page not found</h1></div></Page>
}

function ReviewContent({ hash, gateway, reviewsAvailable, setWorkspaceDestination, state, location }: ReviewScopeProps & {
  state: ReturnType<typeof useReviewState>
  location: ReviewLocation
}) {
  const { review, flagVisit, reviewFilters, setReviewFilters, reviewGrouping, setReviewGrouping } = state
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

  const pullRequestRoute = location.page === "pull-request" ? location : null
  const [pullRequestSelection, setPullRequestSelection] = useState<PullRequestSelection>()
  const selectedPullRequest = pullRequestRoute && pullRequestSelection?.repositoryId === pullRequestRoute.repositoryId
    && pullRequestKey(pullRequestSelection.summary.identity) === pullRequestKey(pullRequestRoute.identity) ? pullRequestSelection : undefined
  useEffect(() => { if (!pullRequestRoute) setPullRequestSelection(undefined) }, [pullRequestRoute])

  switch (location.page) {
    case "pull-request": {
      const reference = location.identity.reference.replace(/^number:/, "#").replace(/^external:/, "")
      const title = "Pull request " + reference
      return <Page title={title} crumbs={[{ title: "Repositories", href: repositoriesHref }, { title }]}>
        <PullRequestDetailPage key={hash} gateway={gateway} repositoryId={location.repositoryId}
          identity={location.identity} selection={selectedPullRequest} />
      </Page>
    }
    case "repositories": return <Page title="Repositories">
      <RepositoryReviews gateway={gateway} reviewsAvailable={reviewsAvailable} onOpenPullRequest={selection => {
        setPullRequestSelection(selection)
        navigateHash(pullRequestHref(selection.repositoryId, selection.summary.identity))
      }} />
    </Page>
    case "review": break
    default:
      location satisfies never
      return <ReviewNotFound />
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
  return <Page title={title} crumbs={crumbs}
    actions={record && recordIds.length > 0 && <ReviewDetailNavigation {...record} ids={recordIds} fromArchive={reviewCollection === "archive"} />}>
    <ReviewPage route={location} collection={reviewCollection} feed={review}
      listView={{ filters: reviewFilters, setFilters: setReviewFilters, grouping: reviewGrouping, setGrouping: setReviewGrouping }}
      finding={detail} flag={flag} openLink={gateway.openExternalLink} />
  </Page>
}
