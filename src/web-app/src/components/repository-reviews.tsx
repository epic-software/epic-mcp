import { useEffect, useState } from "react"
import { ChevronDown, Clock3, ExternalLink, Folder, FolderGit2, GitPullRequest, Search, SlidersHorizontal } from "lucide-react"

import { Badge } from "@/components/ui/badge"
import { Button } from "@/components/ui/button"
import { Collapsible, CollapsibleContent, CollapsibleTrigger } from "@/components/ui/collapsible"
import {
  DropdownMenu, DropdownMenuContent, DropdownMenuLabel, DropdownMenuRadioGroup,
  DropdownMenuRadioItem, DropdownMenuSeparator, DropdownMenuTrigger,
} from "@/components/ui/dropdown-menu"
import { Input } from "@/components/ui/input"
import { findingHref, formatReviewDate } from "@/lib/finding-navigation"
import type { WorkspaceGateway, WorkspaceReviewRepository } from "@/lib/workspace-gateway"
import { filterRepositoryReviews, type RepositoryReviewFilter } from "@/viewmodels/repository-reviews"

const filters: { value: RepositoryReviewFilter; label: string }[] = [
  { value: "all", label: "All repositories" },
  { value: "pull-requests", label: "With pull requests" },
  { value: "findings", label: "With findings" },
]

type PullRequest = WorkspaceReviewRepository["pullRequests"][number]

function PullRequestReviewCard({ pull }: { pull: PullRequest }) {
  const reference = pull.number === null ? pull.externalReference : `#${pull.number}`
  const title = pull.title ?? "Pull request"

  return <article aria-label={reference ? `${reference}: ${title}` : title}
    className="flex min-w-0 flex-col rounded-xl border bg-card p-5 shadow-xs">
    <header className="flex min-w-0 items-start gap-3 border-b pb-4">
      <div className="flex size-10 shrink-0 items-center justify-center rounded-full border border-primary/20 bg-primary/10 text-primary">
        <GitPullRequest aria-hidden="true" className="size-5" />
      </div>
      <div className="min-w-0 flex-1">
        <h3 className="line-clamp-2 break-words font-semibold" title={title}>{title}</h3>
        <div className="mt-1.5 flex flex-wrap items-center gap-x-2 gap-y-1 text-xs text-muted-foreground">
          {reference && <span className="max-w-full truncate font-mono" title={reference}>{reference}</span>}
          {pull.status && <Badge variant="outline" className="px-1.5 py-0 text-[10px] font-normal">{pull.status}</Badge>}
          {pull.isDraft && <Badge variant="outline" className="px-1.5 py-0 text-[10px] font-normal">Draft</Badge>}
        </div>
      </div>
    </header>
    <Collapsible defaultOpen className="flex-1 py-3">
      <div className="mb-3 flex items-center justify-between gap-2">
        <h4 className="flex items-center gap-2 text-sm font-medium">Findings <span className="text-xs font-normal text-muted-foreground">{pull.findings.length}</span></h4>
        <CollapsibleTrigger asChild>
          <Button variant="ghost" size="icon-xs" className="group" aria-label={`Toggle findings for ${reference ?? title}`}>
            <ChevronDown aria-hidden="true" className="transition-transform group-data-[state=open]:rotate-180" />
          </Button>
        </CollapsibleTrigger>
      </div>
      <CollapsibleContent>
        {pull.findings.length === 0 ? <p className="py-3 text-sm text-muted-foreground">No linked findings.</p> : <ul className="space-y-3">
          {pull.findings.map(finding => <li key={finding.id} className="space-y-1">
            <a href={findingHref(finding.id)} className="rounded-sm text-sm font-medium text-primary underline-offset-4 outline-none hover:underline focus-visible:ring-2 focus-visible:ring-ring">{finding.title}</a>
            <p className="break-words text-xs leading-relaxed text-muted-foreground">{finding.description}</p>
            <p className="break-words text-xs text-muted-foreground">{finding.severity} · {finding.displayId}</p>
          </li>)}
        </ul>}
      </CollapsibleContent>
    </Collapsible>
    <footer className="flex flex-wrap items-center justify-between gap-x-3 gap-y-2 border-t pt-3 text-xs text-muted-foreground">
      <p className="flex items-center gap-1.5"><Clock3 aria-hidden="true" className="size-3.5 shrink-0" />Observed <time dateTime={pull.observedAtUtc}>{formatReviewDate(pull.observedAtUtc)}</time> UTC</p>
      {pull.webUrl && <a href={pull.webUrl} target="_blank" rel="noreferrer"
        className="inline-flex items-center gap-1 rounded-sm text-primary underline-offset-4 outline-none hover:underline focus-visible:ring-2 focus-visible:ring-ring">
        Open pull request<ExternalLink aria-hidden="true" className="size-3" />
        <span className="sr-only"> {reference ?? title} (opens in a new tab)</span>
      </a>}
    </footer>
  </article>
}

function RepositoryReviewGroup({ repository }: { repository: WorkspaceReviewRepository }) {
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
      <p className="shrink-0 text-sm text-muted-foreground">{repository.pullRequests.length} pull {repository.pullRequests.length === 1 ? "request" : "requests"}</p>
    </header>
    {repository.pullRequests.length === 0 ? <p className="rounded-xl border border-dashed px-5 py-8 text-sm text-muted-foreground">No linked pull requests.</p>
      : <div className="grid gap-4 md:grid-cols-2 xl:grid-cols-3">
        {repository.pullRequests.map(pull => <PullRequestReviewCard
          key={pull.number !== null ? `number:${pull.number}` : `external:${pull.externalReference}`} pull={pull} />)}
      </div>}
  </section>
}

export function RepositoryReviews({ gateway }: { gateway: WorkspaceGateway }) {
  const [repositories, setRepositories] = useState<WorkspaceReviewRepository[]>()
  const [error, setError] = useState("")
  const [attempt, setAttempt] = useState(0)
  const [query, setQuery] = useState("")
  const [filter, setFilter] = useState<RepositoryReviewFilter>("all")

  useEffect(() => {
    const controller = new AbortController()
    setRepositories(undefined)
    setError("")
    gateway.readReviewCatalog(controller.signal).then(result => {
      if (!controller.signal.aborted) setRepositories(result)
    }, () => {
      if (!controller.signal.aborted) setError("Could not load repository reviews.")
    })
    return () => controller.abort()
  }, [gateway, attempt])

  const visible = filterRepositoryReviews(repositories ?? [], query, filter)
  const pullCount = visible.reduce((count, repository) => count + repository.pullRequests.length, 0)
  const filtered = query.trim() !== "" || filter !== "all"
  function clearFilters() { setQuery(""); setFilter("all") }

  return <section className="mx-auto flex w-full max-w-[1600px] flex-1 flex-col gap-6 px-4 py-8 sm:px-8">
    <header className="space-y-2">
      <h1 className="text-3xl font-semibold tracking-tight">Repositories</h1>
      <p className="text-sm text-muted-foreground">Pull requests and findings across your workspace repositories.</p>
    </header>
    <div className="flex flex-col gap-4 border-y py-5 sm:flex-row sm:items-center sm:justify-between">
      <div>
        <h2 className="text-lg font-semibold">Overview</h2>
        <p role="status" className="mt-1 text-sm text-muted-foreground">
          {repositories ? `${visible.length}${filtered ? ` of ${repositories.length}` : ""} ${repositories.length === 1 ? "repository" : "repositories"} · ${pullCount} pull ${pullCount === 1 ? "request" : "requests"}` : error ? "Repository reviews unavailable" : "Loading repository reviews..."}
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
      {visible.map(repository => <RepositoryReviewGroup key={JSON.stringify([repository.workspaceName, repository.repositoryId, repository.checkoutPath])} repository={repository} />)}
    </div>}
  </section>
}
