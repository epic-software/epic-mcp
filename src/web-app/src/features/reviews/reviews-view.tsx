import { useEffect, useMemo, useState } from "react"
import { navigateHash } from "@epic/web-ui/router"
import { Page } from "@epic/web-ui/chrome/page"
import type { AppBreadcrumb } from "@epic/web-ui/components/app-breadcrumbs"
import type { PageContext, WorkspaceIdentity } from "@epic/web-ui/contracts"

import { createReviewTools } from "./review-tools"
import { RepositoryReviews } from "./repository-reviews.tsx"
import { PullRequestDetailPage } from "./pull-request-detail.tsx"
import { parsePullRequestRoute, pullRequestHref, pullRequestKey } from "./pull-request-detail"
import type { PullRequestSelection } from "./pull-request-loading"
import { ReviewDetailNavigation, ReviewPage } from "./review-page"
import { useReviewFindings } from "./use-review-findings"
import { collectionHref, emptyReviewFilters, filterReviewRows, findingDetail, flagDetail, groupReviewRows, parseReviewRoute, reviewRepositoryName, reviewRows } from "./finding-navigation"
import { repositoriesHref, reviewHref } from "./routes"
import type { WorkspaceReviewGateway } from "../../lib/workspace-gateway"
import type { ReviewGrouping } from "./findings"

export function ReviewsView({ context, hash }: { context: PageContext; hash: string }) {
  const { services, workspace, reviewsAvailable } = context
  const gateway = useMemo(() => createReviewTools(services.bridge, workspace?.id, reviewsAvailable), [services.bridge, workspace?.id, reviewsAvailable])
  return <ReviewSurface hash={hash} gateway={gateway} workspace={workspace} reviewsAvailable={reviewsAvailable} setWorkspaceDestination={context.setWorkspaceDestination} />
}

export function ReviewSurface({ hash, gateway, workspace, reviewsAvailable, setWorkspaceDestination }: {
  hash: string; gateway: WorkspaceReviewGateway; workspace?: WorkspaceIdentity; reviewsAvailable: boolean
  setWorkspaceDestination?: PageContext["setWorkspaceDestination"]
}) {
  const isReviewPage = hash === reviewHref || hash.startsWith(reviewHref + "/")
  const reviewRoute = parseReviewRoute(hash)
  const review = useReviewFindings(gateway, isReviewPage && reviewsAvailable && Boolean(workspace), reviewRoute?.record)
  const [reviewFilters, setReviewFilters] = useState(emptyReviewFilters)
  const [reviewGrouping, setReviewGrouping] = useState<ReviewGrouping>("severity")

  const record = reviewRoute?.record
  const findingId = record?.kind === "Finding" ? record.id : null
  const detail = findingId ? findingDetail(review.model, findingId) : null
  const flag = record?.kind === "Flag" ? flagDetail(review.model, record.id) : null
  const defaultFlagCollection = flag?.decision ? "archive" : "flags"
  const flagVisit = record?.kind === "Flag" && review.visit?.kind === "Flag" ? review.visit : undefined
  const reviewCollection = findingId && review.model.archivedFindingIds.includes(findingId) ? "archive"
    : flagVisit?.collection ?? (flag ? defaultFlagCollection : reviewRoute?.collection ?? "findings")
  const recordIds = flagVisit?.ids ?? (flag
    ? groupReviewRows(filterReviewRows(reviewRows(review.model, reviewCollection), reviewFilters), reviewGrouping)
      .flatMap(group => group.rows).filter(row => row.kind === "Flag").map(row => row.id)
    : detail ? reviewRows(review.model, reviewCollection).filter(row => row.kind === "Finding").map(row => row.id) : [])
  const { beginVisit, clearVisit } = review
  useEffect(() => { if (record) setWorkspaceDestination?.(hash, collectionHref(reviewCollection)) }, [hash, record, reviewCollection, setWorkspaceDestination])
  useEffect(() => {
    if (!record) clearVisit()
  }, [record, clearVisit])
  useEffect(() => {
    if (flag && !flagVisit && recordIds.length) beginVisit({ kind: "Flag", collection: reviewCollection, ids: recordIds })
  }, [flag, flagVisit, recordIds, reviewCollection, beginVisit])

  const pullRequestRoute = useMemo(() => parsePullRequestRoute(hash), [hash])
  const [pullRequestSelection, setPullRequestSelection] = useState<PullRequestSelection>()
  const selectedPullRequest = pullRequestRoute && pullRequestSelection?.repositoryId === pullRequestRoute.repositoryId
    && pullRequestKey(pullRequestSelection.summary.identity) === pullRequestKey(pullRequestRoute.identity) ? pullRequestSelection : undefined
  useEffect(() => { if (!pullRequestRoute) setPullRequestSelection(undefined) }, [pullRequestRoute])

  if (pullRequestRoute) {
    const reference = pullRequestRoute.identity.reference.replace(/^number:/, "#").replace(/^external:/, "")
    const title = "Pull request " + reference
    return <Page title={title} crumbs={[{ title: "Repositories", href: repositoriesHref }, { title }]}>
      <PullRequestDetailPage key={hash} gateway={gateway} repositoryId={pullRequestRoute.repositoryId}
        identity={pullRequestRoute.identity} selection={selectedPullRequest} />
    </Page>
  }
  if (!reviewRoute) return <Page title="Repositories">
    <RepositoryReviews gateway={gateway} reviewsAvailable={reviewsAvailable} onOpenPullRequest={selection => {
      setPullRequestSelection(selection)
      navigateHash(pullRequestHref(selection.repositoryId, selection.summary.identity))
    }} />
  </Page>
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
    actions={record && recordIds.length > 0 && <ReviewDetailNavigation {...record} ids={recordIds} />}>
    <ReviewPage route={reviewRoute} collection={reviewCollection} feed={review}
      listView={{ filters: reviewFilters, setFilters: setReviewFilters, grouping: reviewGrouping, setGrouping: setReviewGrouping }}
      finding={detail} flag={flag} openLink={gateway.openExternalLink}
      beginVisit={(kind, ids) => beginVisit({ kind, ids, collection: reviewCollection })} />
  </Page>
}
