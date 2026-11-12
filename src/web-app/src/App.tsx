import { useEffect, useMemo, useRef, useState, useSyncExternalStore, type ReactNode } from "react"

import { changesPage, type ChangesNavigation } from "@/lib/repository-changes"
import { ChangesPage } from "@/components/changes-page"
import { RepositoryReviews } from "@/components/repository-reviews"
import { PullRequestDetailPage } from "@/components/pull-request-detail"
import { parsePullRequestRoute, pullRequestHref, pullRequestKey } from "@/viewmodels/pull-request-detail"
import type { PullRequestSelection } from "@/lib/pull-request-loading"
import { AppShell } from "@/components/app-shell"
import { SettingsPage } from "@/components/settings-page"
import { ConceptDefinitionsProvider } from "@/modules/domain-driven-design/components/concept-definitions"
import { BoundedContextsPage, ContextDetailPage } from "@/modules/domain-driven-design/components/model-pages"
import { ConceptDetailPage } from "@/modules/domain-driven-design/components/concept-detail-page"
import { FindingNavigation, ReviewPage } from "@/components/review-page"
import { ProcessScenariosPage } from "@/modules/domain-driven-design/components/process-scenarios-page"
import { Button } from "@/components/ui/button"
import { Select, SelectContent, SelectItem, SelectTrigger, SelectValue } from "@/components/ui/select"
import reviewScenarios from "@/modules/domain-driven-design/data/code-review-scenarios.json"
import reviewWorkflow from "@/modules/domain-driven-design/data/review-workflow.json"
import shell from "@/data/shell.json"
import { useReviewFindings } from "@/hooks/use-review-findings"
import { collectionHref, emptyReviewFilters, findingDetail, parseReviewRoute, reviewRepositoryName, reviewRows } from "@/lib/finding-navigation"
import { useModel } from "@/modules/domain-driven-design/hooks/use-model"
import { conceptHref, contextHref } from "@/modules/domain-driven-design/lib/model-navigation"
import type {
  NavigationItem,
  PageViewModel,
  ShellViewModel,
} from "@/viewmodels/app-shell"

import type { ReviewCollection } from "@/viewmodels/findings"
import { workspaceShell } from "@/viewmodels/app-shell"
import type { WorkspaceGateway, WorkspaceIdentity } from "@/lib/workspace-gateway"

const viewModel: ShellViewModel = shell
const reviewProcessId = "raising-flags-findings"

function isDomainPage(pageId: string) {
  return pageId.startsWith("bounded-contexts") || viewModel.groups.some(group => group.items.some(item => pageId === item.id || pageId.startsWith(item.id + "/")))
}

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

export function App({ gateway, workspace, workspaces, onSelectWorkspace, reviewsAvailable, domainDrivenDesignAvailable, displayControl }: {
  gateway: WorkspaceGateway
  workspace?: WorkspaceIdentity
  workspaces: WorkspaceIdentity[]
  onSelectWorkspace: (workspace: WorkspaceIdentity) => void
  reviewsAvailable: boolean
  domainDrivenDesignAvailable: boolean
  displayControl?: ReactNode
}) {
  const navigation = workspaceShell(viewModel, workspace, domainDrivenDesignAvailable)
  const [changesNavigation, setChangesNavigation] = useState<ChangesNavigation>()
  const requestedPageId = useSyncExternalStore(subscribeToPage, getPageId)
  const pageId = requestedPageId === "home" || requestedPageId === "domain" ? navigation.brand.home : requestedPageId
  const isReviewPage = pageId === "review" || pageId.startsWith("review/")
  const reviewRoute = parseReviewRoute(pageId)
  const review = useReviewFindings(gateway, isReviewPage && reviewsAvailable && Boolean(workspace), reviewRoute?.findingId)
  const [reviewFilters, setReviewFilters] = useState(emptyReviewFilters)
  const lastReviewCollection = useRef<ReviewCollection>("findings")
  if (!isReviewPage) lastReviewCollection.current = "findings"
  if (reviewRoute && !reviewRoute.findingId) lastReviewCollection.current = reviewRoute.collection
  const findingId = reviewRoute?.findingId
  const reviewCollection = findingId
    ? review.model.archivedFindingIds.includes(findingId) ? "archive" : lastReviewCollection.current
    : reviewRoute?.collection ?? "findings"
  const detail = findingId ? findingDetail(review.model, findingId) : null
  const findingIds = detail ? reviewRows(review.model, reviewCollection === "archive" ? "archive" : "findings")
    .filter(row => row.kind === "Finding").map(row => row.id) : []
  const { model, error, retry, saveContext, saveConcept, createMember, saveRelationship, removeRelationship, saveField, removeField } = useModel(gateway, domainDrivenDesignAvailable)
  const isReviewScenariosPage = pageId === reviewProcessId || pageId === `${reviewProcessId}/scenarios`
  const isModelPage = pageId === "bounded-contexts" || pageId.startsWith("bounded-contexts/")
  const match = /^bounded-contexts\/([^/]+)(\/concepts(?:\/([^/]+))?)?$/.exec(pageId)
  let contextId: string | undefined
  let conceptId: string | undefined
  try { contextId = match ? decodeURIComponent(match[1]) : undefined; conceptId = match?.[3] ? decodeURIComponent(match[3]) : undefined } catch { contextId = undefined; conceptId = undefined }
  const context = model?.boundedContexts.find((item) => item.id === contextId)
  const concept = model?.concepts.find((item) => item.id === conceptId && item.contextId === contextId)
  const showConcepts = Boolean(match?.[2])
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
  const reviewProcess = resolvePage(reviewProcessId)
  if (isReviewPage && reviewsAvailable) {
    const collectionTitle = reviewCollection === "flags" ? "Flags" : reviewCollection === "archive" ? "Archive" : "Findings"
    const repositoryName = detail?.finding.owner.repositoryName
      ?? reviewRepositoryName(reviewRows(review.model, reviewCollection), reviewFilters)
    const findingLabel = detail ? detail.finding.displayId ?? detail.finding.id : findingId
    const currentCrumb = findingLabel ?? (reviewRoute ? null : "Review page not found")
    page = {
      id: "review",
      title: detail ? `${findingLabel}: ${detail.content.title}` : findingId ? "Finding not found" : currentCrumb ?? collectionTitle,
      breadcrumbs: [
        { title: repositoryName, href: "#review" },
        { title: collectionTitle, href: currentCrumb ? collectionHref(reviewCollection) : undefined, showOnMobile: Boolean(currentCrumb) },
        ...(currentCrumb ? [{ title: currentCrumb }] : []),
      ],
    }
  }
  if (isReviewScenariosPage) {
    page = {
      ...reviewProcess,
      title: `Scenarios: ${reviewProcess.title}`,
      breadcrumbs: [
        { title: "Processes" },
        { title: reviewProcess.title, href: `#${reviewProcessId}` },
        { title: "Scenarios" },
      ],
    }
  }
  if (context) {
    page = {
      id: pageId,
      title: concept ? `${concept.name}: ${context.name}` : conceptId ? "Concept not found" : showConcepts ? `Concepts: ${context.name}` : context.name,
      breadcrumbs: [
        { title: "Bounded contexts", href: "#bounded-contexts" },
        { title: context.name, href: showConcepts ? contextHref(context.id) : undefined },
        ...(showConcepts ? [{ title: "Concepts", href: conceptId ? `${contextHref(context.id)}/concepts` : undefined }] : []),
        ...(concept ? [{ title: concept.name, href: conceptHref(context.id, concept.id) }] : conceptId ? [{ title: "Concept not found" }] : []),
      ],
    }
  } else if (isModelPage && !model) {
    page = { id: "bounded-contexts", title: "Bounded contexts", breadcrumbs: [{ title: "Bounded contexts" }] }
  }

  useEffect(() => {
    document.title = `${page.title} | ${navigation.brand.name}`
  }, [page.title, navigation.brand.name])

  useEffect(() => {
    window.scrollTo({ top: 0, left: 0 })
  }, [pageId])

  function selectWorkspace(id: string) {
    const selected = workspaces.find(item => item.id === id)
    if (!selected || selected.id === workspace?.id) return
    if (pullRequestRoute) window.location.hash = "#repositories"
    if (findingId) window.location.hash = collectionHref(reviewCollection)
    onSelectWorkspace(selected)
  }

  const workspaceControl = (
    <Select value={workspace?.id ?? ""} onValueChange={selectWorkspace}>
      <SelectTrigger aria-label="Workspace" size="sm"
        className="w-[clamp(7rem,36vw,13rem)] min-w-0 border-top-navigation-accent bg-top-navigation text-top-navigation-foreground data-[placeholder]:text-top-navigation-foreground/80 sm:w-[clamp(8rem,20vw,14rem)]">
        <SelectValue placeholder="Select workspace" />
      </SelectTrigger>
      <SelectContent position="popper" align="end" className="max-w-[calc(100vw-1rem)]">
        {workspaces.map(item => <SelectItem key={item.id} value={item.id}>{item.name}</SelectItem>)}
      </SelectContent>
    </Select>
  )

  return (
    <ConceptDefinitionsProvider model={model} contextId={isReviewScenariosPage ? reviewScenarios.contextId : contextId} pageKey={pageId}>
    <AppShell viewModel={navigation} page={page} workspaceControl={workspaceControl} displayControl={<>
      {displayControl}
      {detail && <FindingNavigation id={detail.finding.id} findingIds={findingIds} />}
    </>}>
      {!domainDrivenDesignAvailable && isDomainPage(pageId) ? <p role="status" className="p-6">Enable the DomainDrivenDesign module to use DOMAIN.</p>
        : isModelPage && error ? <div role="alert" className="m-auto max-w-md space-y-4 rounded-xl border p-6"><h1 className="font-semibold">Unable to load the domain model</h1><p className="text-sm text-muted-foreground">{error}</p><Button variant="outline" onClick={retry}>Try again</Button></div>
        : isModelPage && !model ? <p role="status" className="p-4 text-sm text-muted-foreground">Loading domain model...</p>
        : pageId === "bounded-contexts" && model ? <BoundedContextsPage model={model} onSave={saveContext} />
        : context && concept && model ? <ConceptDetailPage key={concept.id} context={context} concept={concept} model={model} onSaveConcept={saveConcept} onCreateMember={createMember} onSaveRelationship={saveRelationship} onRemoveRelationship={removeRelationship} onSaveField={saveField} onRemoveField={removeField} />
        : context && conceptId ? <div className="space-y-3 p-6"><h1 className="text-xl font-semibold">Concept not found</h1><a className="text-sm underline" href={`${contextHref(context.id)}/concepts`}>Back to concepts</a></div>
        : context && model ? <ContextDetailPage key={context.id} context={context} concepts={model.concepts.filter((concept) => concept.contextId === context.id)} model={model} showConcepts={showConcepts} workflow={context.id === reviewWorkflow.contextId ? reviewWorkflow : undefined} onSaveContext={saveContext} onSaveConcept={saveConcept} onSaveField={saveField} onRemoveField={removeField} />
        : isModelPage ? <div className="space-y-3 p-6"><h1 className="text-xl font-semibold">Bounded context not found</h1><a className="text-sm underline" href="#bounded-contexts">All bounded contexts</a></div>
        : isReviewScenariosPage ? <ProcessScenariosPage title={reviewProcess.title} viewModel={reviewScenarios} />
        : pageId === "settings" ? <SettingsPage gateway={gateway} />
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
        : isReviewPage ? <ReviewPage route={reviewRoute} detail={detail} collection={reviewCollection} model={review.model} loading={review.loading} loadError={review.loadError} filters={reviewFilters} setFilters={setReviewFilters} onDecideFlag={review.decideFlag} onReadDetail={review.readDetail} hasMore={review.hasMore} onLoadMore={review.loadMore} openLink={gateway.openExternalLink} />
        : viewModel.primaryNavigation.some((item) => item.id === pageId) ? <div className="mx-auto flex w-full max-w-[1600px] flex-1 flex-col gap-6 px-4 py-8 sm:px-8"><h1 className="text-2xl font-semibold tracking-tight">{page.title}</h1><div className="flex min-h-56 flex-col items-center justify-center gap-2 rounded-xl border border-dashed bg-card px-6 text-center"><h2 className="text-sm font-medium">No {page.title.toLowerCase()} content yet</h2><p className="text-sm text-muted-foreground">This page is ready for content.</p></div></div>
        : null}
    </AppShell>
    </ConceptDefinitionsProvider>
  )
}
