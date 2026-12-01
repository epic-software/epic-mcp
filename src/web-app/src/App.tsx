import { useEffect, useMemo, useRef, useState, useSyncExternalStore, type ReactNode } from "react"

import { changesPage, type ChangesNavigation } from "@/lib/repository-changes"
import { ChangesPage } from "@/components/changes-page"
import { RepositoryReviews } from "@/components/repository-reviews"
import { PullRequestDetailPage } from "@/components/pull-request-detail"
import { parsePullRequestRoute, pullRequestHref, pullRequestKey } from "@/viewmodels/pull-request-detail"
import type { PullRequestSelection } from "@/lib/pull-request-loading"
import { AppShell } from "@/components/app-shell"
import { SettingsPage } from "@/components/settings-page"
import { ReviewDetailNavigation, ReviewPage } from "@/components/review-page"
import shell from "@/data/shell.json"
import { useReviewFindings } from "@/hooks/use-review-findings"
import { collectionHref, emptyReviewFilters, filterReviewRows, findingDetail, flagDetail, groupReviewRows, parseReviewRoute, reviewRepositoryName, reviewRows } from "@/lib/finding-navigation"
import type {
  NavigationItem,
  PageViewModel,
  ShellViewModel,
} from "@/viewmodels/app-shell"

import type { ReviewCollection, ReviewGrouping } from "@/viewmodels/findings"
import { workspaceShell } from "@/viewmodels/app-shell"
import type { WorkspaceGateway, WorkspaceIdentity } from "@/lib/workspace-gateway"

const viewModel: ShellViewModel = shell

function subscribeToPage(onChange: () => void) {
  window.addEventListener("hashchange", onChange)
  return () => window.removeEventListener("hashchange", onChange)
}

function getPageId() {
  const id = window.location.hash.slice(1)
  return id || "home"
}

function findPage(items: NavigationItem[], id: string, parents: string[]): PageViewModel | undefined {
  for (const item of items) {
    if (item.id === id) {
      return {
        id: item.id,
        title: item.title,
        breadcrumbs: [...parents, item.title].map((title) => ({ title })),
      }
    }

    const child = item.items && findPage(item.items, id, [...parents, item.title])
    if (child) return child
  }
}

function resolvePage(id: string): PageViewModel {
  const primaryPage = viewModel.primaryNavigation.find((item) => item.id === id)
  if (primaryPage) return { id, title: primaryPage.title, breadcrumbs: [{ title: primaryPage.title }] }

  for (const group of [...viewModel.groups, viewModel.footer]) {
    const page = findPage(group.items, id, [group.title])
    if (page) return page
  }

  return { id: "not-found", title: "Page not found", breadcrumbs: [{ title: "Page not found" }] }
}

export function App({ gateway, workspace, workspaces, onSelectWorkspace, reviewsAvailable, displayControl }: {
  gateway: WorkspaceGateway
  workspace?: WorkspaceIdentity
  workspaces: WorkspaceIdentity[]
  onSelectWorkspace: (workspace: WorkspaceIdentity) => void
  reviewsAvailable: boolean
  displayControl?: ReactNode
}) {
  const navigation = workspaceShell(viewModel, workspace)
  const [changesNavigation, setChangesNavigation] = useState<ChangesNavigation>()
  const requestedPageId = useSyncExternalStore(subscribeToPage, getPageId)
  const pageId = requestedPageId === "home" ? navigation.brand.home : requestedPageId
  const isReviewPage = pageId === "review" || pageId.startsWith("review/")
  const reviewRoute = parseReviewRoute(pageId)
  const review = useReviewFindings(gateway, isReviewPage && reviewsAvailable && Boolean(workspace), reviewRoute?.record)
  const [reviewFilters, setReviewFilters] = useState(emptyReviewFilters)
  const [reviewGrouping, setReviewGrouping] = useState<ReviewGrouping>("severity")
  const lastReviewCollection = useRef<ReviewCollection>("findings")
  const flagVisit = useRef<{ collection: "flags" | "archive"; ids: string[] }>(null)
  if (!isReviewPage) lastReviewCollection.current = "findings"
  const record = reviewRoute?.record
  if (record?.kind !== "Flag") flagVisit.current = null
  if (reviewRoute && !record) lastReviewCollection.current = reviewRoute.collection
  const findingId = record?.kind === "Finding" ? record.id : null
  const detail = findingId ? findingDetail(review.model, findingId) : null
  const flag = record?.kind === "Flag" ? flagDetail(review.model, record.id) : null
  let reviewCollection = reviewRoute?.collection ?? "findings"
  if (findingId) reviewCollection = review.model.archivedFindingIds.includes(findingId) ? "archive" : lastReviewCollection.current
  if (flag && !flagVisit.current) {
    // A verdict moves the Flag to Archive while the reviewer is still using the opening list.
    const collection = flag.decision ? "archive" : "flags"
    const rows = filterReviewRows(reviewRows(review.model, collection), reviewFilters)
    const ids = groupReviewRows(rows, reviewGrouping).flatMap(group => group.rows)
      .filter(row => row.kind === "Flag").map(row => row.id)
    flagVisit.current = { collection, ids }
  }
  if (flagVisit.current) reviewCollection = flagVisit.current.collection
  const recordIds = flagVisit.current?.ids ?? (detail
    ? reviewRows(review.model, reviewCollection === "archive" ? "archive" : "findings").filter(row => row.kind === "Finding").map(row => row.id)
    : [])
  const finding = detail ? { detail, issueActions: {
    onReadIssueTarget: review.readIssueTarget, onOpenIssue: review.openIssue, onReadIssueAttempts: review.readIssueAttempts,
  } } : undefined
  const pullRequestRoute = useMemo(() => parsePullRequestRoute(pageId), [pageId])
  const [pullRequestSelection, setPullRequestSelection] = useState<PullRequestSelection>()
  const selectedPullRequest = pullRequestRoute && pullRequestSelection?.repositoryId === pullRequestRoute.repositoryId
    && pullRequestKey(pullRequestSelection.summary.identity) === pullRequestKey(pullRequestRoute.identity) ? pullRequestSelection : undefined
  useEffect(() => { if (!pullRequestRoute) setPullRequestSelection(undefined) }, [pullRequestRoute])
  let page = resolvePage(isReviewPage && !reviewsAvailable ? "review" : pageId)
  if (pullRequestRoute) {
    const reference = pullRequestRoute.identity.reference.replace(/^number:/, "#").replace(/^external:/, "")
    const title = `Pull request ${reference}`
    page = { id: "repositories", title, breadcrumbs: [{ title: "Repositories", href: "#repositories" }, { title }] }
  }
  if (pageId === "changes") page = changesPage(workspace?.repositories?.some(repository => repository.id === changesNavigation?.repositoryId) ? changesNavigation : undefined)
  if (isReviewPage && reviewsAvailable) {
    const collectionTitle = reviewCollection === "flags" ? "Flags" : reviewCollection === "archive" ? "Archive" : "Findings"
    const repositoryName = detail?.finding.owner.repositoryName ?? flag?.owner.repositoryName
      ?? reviewRepositoryName(reviewRows(review.model, reviewCollection), reviewFilters)
    const recordLabel = detail?.finding.displayId ?? flag?.displayId ?? record?.id
    const content = detail?.content ?? flag?.content
    const currentCrumb = recordLabel ?? (reviewRoute ? null : "Review page not found")
    page = {
      id: "review",
      title: content ? `${recordLabel}: ${content.title}` : currentCrumb ?? collectionTitle,
      breadcrumbs: [
        { title: repositoryName, href: "#review" },
        { title: collectionTitle, href: currentCrumb ? collectionHref(reviewCollection) : undefined },
        ...(currentCrumb ? [{ title: currentCrumb }] : []),
      ],
    }
  }
  useEffect(() => {
    document.title = `${page.title} | Epic workspace`
  }, [page.title])

  useEffect(() => {
    window.scrollTo({ top: 0, left: 0 })
  }, [pageId])

  function selectWorkspace(id: string) {
    const selected = workspaces.find(item => item.id === id)
    if (!selected || selected.id === workspace?.id) return
    if (pullRequestRoute) window.location.hash = "#repositories"
    if (record) window.location.hash = collectionHref(reviewCollection)
    onSelectWorkspace(selected)
  }

  return (
    <AppShell viewModel={navigation} page={page} workspaceNavigation={{ current: workspace, workspaces, onSelect: selectWorkspace }} displayControl={<>
      {displayControl}
      {record && recordIds.length > 0 && <ReviewDetailNavigation {...record} ids={recordIds} />}
    </>}>
      {pageId === "settings" ? <SettingsPage gateway={gateway} />
        : !workspace && (pageId === "repositories" || pullRequestRoute || isReviewPage)
          ? <p role="status" className="p-6">Select a workspace to see its repositories and review records.</p>
        : pageId === "changes" ? workspace
          ? <ChangesPage key={workspace.id} gateway={gateway} repositories={workspace.repositories ?? []} onNavigationChange={setChangesNavigation} />
          : <p role="status" className="p-6">Select a workspace to see repository changes.</p>
        : pageId === "repositories" && !reviewsAvailable ? <p role="status" className="p-6">Enable the Reviews module to browse pull requests.</p>
        : pageId === "repositories" ? <RepositoryReviews gateway={gateway} reviewsAvailable={reviewsAvailable} onOpenPullRequest={selection => {
          setPullRequestSelection(selection)
          window.location.hash = pullRequestHref(selection.repositoryId, selection.summary.identity)
        }} />
        : pullRequestRoute && !reviewsAvailable ? <p role="status" className="p-6">Enable the Reviews module to open a pull request review.</p>
        : pullRequestRoute ? <PullRequestDetailPage key={pageId} gateway={gateway} repositoryId={pullRequestRoute.repositoryId} identity={pullRequestRoute.identity} selection={selectedPullRequest} />
        : isReviewPage && !reviewsAvailable ? <p role="status" className="p-6">Enable the Reviews module to view Findings and review Flags.</p>
        : isReviewPage ? <ReviewPage route={reviewRoute} finding={finding} flag={flag} detailStatus={review.detailStatus} onRetryDetail={review.retryDetail} collection={reviewCollection} model={review.model} overviewLoading={review.overviewLoading} loadError={review.loadError} refreshFailedAfterDecision={review.refreshFailedAfterDecision} onRefresh={review.refresh} filters={reviewFilters} setFilters={setReviewFilters} grouping={reviewGrouping} setGrouping={setReviewGrouping} decisionAttempts={review.decisionAttempts} onDecideFlag={review.decideFlag} onReadDetail={review.readDetail} onPostComment={review.postComment} hasMore={review.hasMore} onLoadMore={review.loadMore} openLink={gateway.openExternalLink} />
        : viewModel.primaryNavigation.some((item) => item.id === pageId) ? <div className="mx-auto flex w-full max-w-[1600px] flex-1 flex-col gap-6 px-4 py-8 sm:px-8"><h1 className="text-2xl font-semibold tracking-tight">{page.title}</h1><div className="flex min-h-56 flex-col items-center justify-center gap-2 rounded-xl border border-dashed bg-card px-6 text-center"><h2 className="text-sm font-medium">No {page.title.toLowerCase()} content yet</h2><p className="text-sm text-muted-foreground">This page is ready for content.</p></div></div>
        : null}
    </AppShell>
  )
}
