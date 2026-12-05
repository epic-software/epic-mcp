import { useEffect, useLayoutEffect, useRef, useState } from "react"
import { AlertTriangle, Clock3, Ellipsis, ExternalLink, Folder, FolderGit2, GitPullRequest, Search, SlidersHorizontal } from "lucide-react"
import { Markdown } from "@epic/web-ui/components/markdown"

import { ProviderLinkFallback } from "@/components/provider-link"
import { Alert, AlertDescription, AlertTitle } from "@/components/ui/alert"
import { Badge } from "@/components/ui/badge"
import { Button } from "@/components/ui/button"
import { Card, CardContent, CardFooter, CardHeader } from "@/components/ui/card"
import {
  DropdownMenu, DropdownMenuContent, DropdownMenuItem, DropdownMenuLabel, DropdownMenuRadioGroup,
  DropdownMenuRadioItem, DropdownMenuSeparator, DropdownMenuTrigger,
} from "@/components/ui/dropdown-menu"
import { Input } from "@/components/ui/input"
import { useExternalLink } from "@/hooks/use-external-link"
import { formatReviewDate } from "@/lib/finding-navigation"
import type { PullRequestGateway, RepositoryReviewCatalog } from "@/lib/workspace-gateway"
import { retainPullRequest, type PullRequestSelection } from "@/lib/pull-request-loading"
import { filterRepositoryReviews, type RepositoryReviewFilter } from "@/viewmodels/repository-reviews"
import { pullRequestKey } from "@/viewmodels/pull-request-detail"

const filters: { value: RepositoryReviewFilter; label: string }[] = [
  { value: "all", label: "All repositories" },
  { value: "pull-requests", label: "With active pull requests" },
]

type PullRequest = RepositoryReviewCatalog["pullRequests"][number]

function PullRequestReviewCard({ pull, onReview, openLink, reviewsAvailable }: {
  pull: PullRequest
  onReview: (pull: PullRequest) => void
  reviewsAvailable: boolean
  openLink: PullRequestGateway["openExternalLink"]
}) {
  const link = useExternalLink(openLink)
  const reference = pull.number === null ? pull.externalReference : `#${pull.number}`
  const title = pull.title ?? "Pull request"
  const author = pull.createdBy?.trim()
  const url = pull.webUrl

  return <Card role="article" aria-label={reference ? `${reference}: ${title}` : title}
    className="min-w-0 gap-0 rounded-xl p-5 shadow-xs">
    <CardHeader className="flex min-w-0 items-start gap-3 border-b px-0 pb-4">
      <div className="flex size-10 shrink-0 items-center justify-center rounded-full border border-primary/20 bg-primary/10 text-primary">
        <GitPullRequest aria-hidden="true" className="size-5" />
      </div>
      <div className="min-w-0 flex-1">
        <h3 className="line-clamp-2 break-words font-semibold" title={title}>{title}</h3>
        <div className="mt-1.5 flex flex-wrap items-center gap-x-2 gap-y-1 text-xs text-muted-foreground">
          {(reference || author) && <span className="min-w-0 wrap-anywhere">
            {reference && <span className="font-mono">{reference}</span>}
            {author && <>{reference && <span aria-hidden="true"> · </span>}opened by {author}</>}
          </span>}
          {pull.status && <Badge variant="outline" className="px-1.5 py-0 text-[10px] font-normal">{pull.status}</Badge>}
          {pull.isDraft && <Badge variant="outline" className="px-1.5 py-0 text-[10px] font-normal">Draft</Badge>}
        </div>
      </div>
      {url && <DropdownMenu>
        <DropdownMenuTrigger asChild>
          <Button variant="ghost" size="icon-sm" className="shrink-0" aria-label={`Actions for pull request ${reference ?? title}`}>
            <Ellipsis aria-hidden="true" />
          </Button>
        </DropdownMenuTrigger>
        <DropdownMenuContent align="end">
          <DropdownMenuItem onSelect={() => link.open(url)}>
            <ExternalLink aria-hidden="true" />Open pull request
          </DropdownMenuItem>
        </DropdownMenuContent>
      </DropdownMenu>}
    </CardHeader>
    <CardContent className="flex-1 space-y-3 px-0 py-4">
      <div className="min-w-0 space-y-2 text-sm text-muted-foreground">
        <Markdown markdown={pull.description ?? ""} emptyMessage="No description provided." openLink={openLink} />
      </div>
      {url && link.blockedUrl !== null && <div className="space-y-1"><ProviderLinkFallback url={url} /></div>}
    </CardContent>
    <CardFooter className="flex flex-wrap items-center justify-between gap-x-3 gap-y-2 border-t px-0 text-xs [.border-t]:pt-3 text-muted-foreground">
      <p className="flex items-center gap-1.5"><Clock3 aria-hidden="true" className="size-3.5 shrink-0" />Observed <time dateTime={pull.observedAtUtc}>{formatReviewDate(pull.observedAtUtc)}</time> UTC</p>
      <Button size="sm" className="ml-auto" disabled={!reviewsAvailable} onClick={() => onReview(pull)}>{pull.isLocal ? "Open review" : "Review"}</Button>
    </CardFooter>
  </Card>
}

function RepositoryReviewGroup({ repository, onReview, onRetry, openLink, reviewsAvailable }: {
  repository: RepositoryReviewCatalog
  onReview: (pull: PullRequest) => void
  onRetry: () => void
  reviewsAvailable: boolean
  openLink: PullRequestGateway["openExternalLink"]
}) {
  return <section aria-label={`${repository.repositoryName} in ${repository.workspaceName}`} className="min-w-0 space-y-4">
    <header className="flex flex-col gap-3 border-b pb-4 sm:flex-row sm:items-center sm:justify-between">
      <div className="flex min-w-0 items-start gap-3">
        <FolderGit2 aria-hidden="true" className="mt-1 size-5 shrink-0 text-primary" />
        <div className="min-w-0 space-y-1">
          <div className="flex flex-wrap items-center gap-x-2 gap-y-1">
            <h2 className="min-w-0 break-words text-lg font-semibold">{repository.repositoryName}</h2>
            {repository.shortName && repository.shortName !== repository.repositoryName && <Badge variant="outline" className="max-w-full border-primary/30 bg-primary/10 text-primary">
              <span className="truncate" title={repository.shortName}>{repository.shortName}</span>
            </Badge>}
          </div>
          <p className="break-words text-sm text-muted-foreground">{repository.workspaceName}</p>
          {repository.checkoutPath && <p className="flex min-w-0 items-center gap-1.5 text-xs text-muted-foreground" title={repository.checkoutPath}>
            <Folder aria-hidden="true" className="size-3.5 shrink-0" /><span className="truncate font-mono">{repository.checkoutPath}</span>
          </p>}
        </div>
      </div>
      {!repository.loadError && <p className="shrink-0 text-sm text-muted-foreground">{repository.pullRequests.length} pull {repository.pullRequests.length === 1 ? "request" : "requests"}</p>}
    </header>
    {repository.reviewError && <Alert><AlertTitle>Review status unavailable</AlertTitle><AlertDescription>
      <p>{repository.reviewError}</p><Button variant="outline" size="sm" className="mt-2" onClick={onRetry}>Try again</Button>
    </AlertDescription></Alert>}
    {repository.loadError ? <Alert variant="destructive">
      <AlertTriangle aria-hidden="true" />
      <AlertTitle>Pull requests unavailable</AlertTitle>
      <AlertDescription className="min-w-0 wrap-anywhere">
        <p>{repository.loadError}</p>
        <Button variant="outline" size="sm" className="mt-2" onClick={onRetry}>Try again</Button>
      </AlertDescription>
    </Alert>
      : repository.pullRequests.length === 0 ? <p className="rounded-xl border border-dashed px-5 py-8 text-sm text-muted-foreground">No active pull requests.</p>
      : <div className="grid gap-4 md:grid-cols-2 xl:grid-cols-3">
        {repository.pullRequests.map(pull => <PullRequestReviewCard
          key={pullRequestKey(pull.identity)} pull={pull} onReview={onReview} openLink={openLink} reviewsAvailable={reviewsAvailable && !repository.reviewError} />)}
      </div>}
  </section>
}

export function RepositoryReviews({ gateway, onOpenPullRequest, reviewsAvailable }: { gateway: Pick<PullRequestGateway, "openExternalLink" | "readReviewCatalog" | "reviewPullRequest">; reviewsAvailable: boolean; onOpenPullRequest: (selection: PullRequestSelection) => void }) {
  const [repositories, setRepositories] = useState<RepositoryReviewCatalog[]>()
  const [error, setError] = useState("")
  const [attempt, setAttempt] = useState(0)
  const [retaining, setRetaining] = useState(false)
  const listVisit = useRef<{ retaining: boolean }>(null)
  const [retentionError, setRetentionError] = useState("")
  const [query, setQuery] = useState("")
  const [filter, setFilter] = useState<RepositoryReviewFilter>("all")

  // biome-ignore lint/correctness/useExhaustiveDependencies(gateway): A workspace change ends this list visit.
  useLayoutEffect(() => {
    listVisit.current = { retaining: false }
    setRetaining(false)
    setRetentionError("")
    return () => { listVisit.current = null }
  }, [gateway])

  // biome-ignore lint/correctness/useExhaustiveDependencies(attempt): Retry reloads the pull request catalog.
  useEffect(() => {
    const controller = new AbortController()
    setRepositories(undefined)
    setError("")
    gateway.readReviewCatalog(controller.signal).then(result => {
      if (!controller.signal.aborted) setRepositories(result)
    }, error => {
      if (!controller.signal.aborted) setError(error instanceof Error ? error.message : "Could not load pull requests.")
    })
    return () => controller.abort()
  }, [gateway, attempt])

  const visible = filterRepositoryReviews(repositories ?? [], query, filter)
  const pullCount = visible.reduce((count, repository) => count + repository.pullRequests.length, 0)
  const filtered = query.trim() !== "" || filter !== "all"
  function clearFilters() { setQuery(""); setFilter("all") }

  async function review(selection: PullRequestSelection) {
    const visit = listVisit.current
    if (!visit || visit.retaining) return
    visit.retaining = true
    setRetaining(true)
    setRetentionError("")
    const route = window.location.hash
    const isCurrent = () => listVisit.current === visit && window.location.hash === route
    try {
      const retained = await retainPullRequest(gateway, selection)
      if (isCurrent()) onOpenPullRequest(retained)
    } catch (failure) {
      if (isCurrent()) setRetentionError(failure instanceof Error ? failure.message : "Could not retain the pull request.")
    } finally {
      visit.retaining = false
      if (listVisit.current === visit) setRetaining(false)
    }
  }

  return <section className="mx-auto flex w-full max-w-[1600px] flex-1 flex-col gap-6 px-4 py-8 sm:px-8">
    <header className="space-y-2">
      <h1 className="text-3xl font-semibold tracking-tight">Repositories</h1>
      <p className="text-sm text-muted-foreground">Active pull requests across your workspace repositories.</p>
    </header>
    {!reviewsAvailable && <p role="status" className="text-sm text-muted-foreground">Enable the Reviews module to start or open a pull request review.</p>}
    <div className="flex flex-col gap-4 border-y py-5 sm:flex-row sm:items-center sm:justify-between">
      <div>
        <h2 className="text-lg font-semibold">Overview</h2>
        <p role="status" className="mt-1 text-sm text-muted-foreground">
          {repositories ? `${visible.length}${filtered ? ` of ${repositories.length}` : ""} ${repositories.length === 1 ? "repository" : "repositories"} · ${pullCount} pull ${pullCount === 1 ? "request" : "requests"}` : error ? "Pull requests unavailable" : "Loading pull requests..."}
        </p>
      </div>
      <div className="flex min-w-0 flex-wrap items-center gap-2 sm:flex-nowrap">
        <div className="relative min-w-0 flex-1 sm:w-72">
          <Search aria-hidden="true" className="pointer-events-none absolute top-2.5 left-3 size-4 text-muted-foreground" />
          <Input type="search" aria-label="Search repositories or pull requests" placeholder="Search repositories or pull requests..."
            className="pl-9" value={query} onChange={event => setQuery(event.target.value)} disabled={!repositories} />
        </div>
        <DropdownMenu>
          <DropdownMenuTrigger asChild>
            <Button variant="outline" disabled={!repositories} className={filter !== "all" ? "border-primary text-primary" : undefined}>
              <SlidersHorizontal aria-hidden="true" />{filter === "all" ? "Filter" : filters.find(item => item.value === filter)?.label}
            </Button>
          </DropdownMenuTrigger>
          <DropdownMenuContent align="end">
            <DropdownMenuLabel>Show repositories</DropdownMenuLabel>
            <DropdownMenuSeparator />
            <DropdownMenuRadioGroup value={filter} onValueChange={value => setFilter(value as RepositoryReviewFilter)}>
              {filters.map(item => <DropdownMenuRadioItem key={item.value} value={item.value}>{item.label}</DropdownMenuRadioItem>)}
            </DropdownMenuRadioGroup>
          </DropdownMenuContent>
        </DropdownMenu>
      </div>
    </div>
    {retentionError && <p role="alert" className="text-sm text-destructive">{retentionError}</p>}
    {error ? <div className="flex flex-col items-center gap-3 rounded-xl border bg-card px-6 py-12 text-center">
      <p role="alert">{error}</p><Button variant="outline" onClick={() => setAttempt(value => value + 1)}>Try again</Button>
    </div> : !repositories ? <div aria-hidden="true" className="grid gap-4 md:grid-cols-2 xl:grid-cols-3">
      {[0, 1, 2].map(item => <div key={item} className="h-64 animate-pulse rounded-xl border bg-muted/30" />)}
    </div> : visible.length === 0 ? <div className="flex flex-col items-center gap-3 rounded-xl border border-dashed bg-card px-6 py-12 text-center">
      <FolderGit2 aria-hidden="true" className="mb-1 size-8 text-muted-foreground" />
      <h3 className="font-medium">{repositories.length === 0 ? "No repositories yet" : "No matching repositories"}</h3>
      <p className="text-sm text-muted-foreground">{repositories.length === 0 ? "No repositories are registered in this Workspace." : "Try another search or clear the filters."}</p>
      {filtered && <Button variant="outline" onClick={clearFilters}>Clear filters</Button>}
    </div> : <div className="space-y-8">
      {visible.map(repository => <RepositoryReviewGroup key={JSON.stringify([repository.workspaceName, repository.repositoryId, repository.checkoutPath])} repository={repository} reviewsAvailable={reviewsAvailable && !retaining} openLink={gateway.openExternalLink} onRetry={() => setAttempt(value => value + 1)}
        onReview={pull => void review({ repositoryId: repository.repositoryId, repositoryName: repository.repositoryName, summary: pull })} />)}
    </div>}
  </section>
}
