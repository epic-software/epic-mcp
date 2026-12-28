import { Fragment, useState } from "react"
import { GitBranch, GitCommitHorizontal, RefreshCw } from "lucide-react"
import { Badge } from "@epic/web-ui/components/badge"
import { Button } from "@epic/web-ui/components/button"
import { ProviderLink } from "@epic/web-ui/components/provider-link"
import { Select, SelectContent, SelectItem, SelectTrigger, SelectValue } from "@epic/web-ui/components/select"
import { Table, TableBody, TableCell, TableHead, TableHeader, TableRow } from "@epic/web-ui/components/table"
import { useToolRead } from "@epic/web-ui/tool-read"
import type { useWorkspaceRepositoryCatalog } from "./repository-catalog"
import type { RepositoryCommit, RepositoryMainActivityLinks } from "./workspace-contracts"
import type { createWorkspaceTools } from "./workspace-tools"

const commitDate = new Intl.DateTimeFormat(undefined, { dateStyle: "long" })

function CommitTable({ commits, links, missingPullRequest, openLink }: {
  commits: RepositoryCommit[]
  links?: RepositoryMainActivityLinks["links"]
  missingPullRequest: "No hosted connection" | "None verified" | "Unknown"
  openLink: (url: string) => Promise<void>
}) {
  const dates = commits.map(({ committedAt }) => {
    const date = new Date(committedAt)
    return Number.isNaN(date.getTime()) ? null : { iso: date.toISOString(), label: commitDate.format(date) }
  })
  return <Table aria-label="Recent default branch commits" containerProps={{ className: "rounded-lg border" }}>
    <TableHeader className="bg-muted/40">
      <TableRow>
        <TableHead scope="col" className="ps-4">Commit</TableHead>
        <TableHead scope="col" className="whitespace-normal">Pull request</TableHead>
        <TableHead scope="col" className="pe-4 text-end">SHA</TableHead>
      </TableRow>
    </TableHeader>
    <TableBody>
      {commits.map((commit, index) => {
        const date = dates[index]
        const link = links?.[commit.sha]
        return <Fragment key={commit.sha}>
          {(index === 0 || date?.label !== dates[index - 1]?.label) && <TableRow className="bg-muted/40 hover:bg-muted/40">
            <TableCell colSpan={3} className="ps-4 text-xs font-medium text-muted-foreground">
              {date ? <time dateTime={date.iso}>{date.label}</time> : "Unknown date"}
            </TableCell>
          </TableRow>}
          <TableRow>
            <TableCell className="min-w-0 py-3 ps-4 whitespace-normal">
              <div className="flex items-start gap-2">
                <GitCommitHorizontal aria-hidden className="mt-0.5 hidden size-4 shrink-0 text-muted-foreground sm:block" />
                <div className="min-w-0 wrap-anywhere">
                  <p className="font-medium">{commit.subject || "(No commit message)"}</p>
                  <p className="mt-0.5 text-xs text-muted-foreground">{commit.author}</p>
                </div>
              </div>
            </TableCell>
            <TableCell>
              {link?.pullRequestUrl && link.pullRequestNumber !== null
                ? <ProviderLink url={link.pullRequestUrl} openLink={openLink} inline><span className="sr-only">Pull request </span>#{link.pullRequestNumber}</ProviderLink>
                : <span className="whitespace-normal text-muted-foreground">{missingPullRequest}</span>}
            </TableCell>
            <TableCell className="pe-4 text-end">
              {link?.commitUrl
                ? <ProviderLink url={link.commitUrl} openLink={openLink} inline title="Open commit"><code>{commit.shortSha}</code></ProviderLink>
                : <code title={commit.sha}>{commit.shortSha}</code>}
            </TableCell>
          </TableRow>
        </Fragment>
      })}
    </TableBody>
  </Table>
}

export function MainActivity({ workspaceId, gateway, catalog, openLink }: {
  workspaceId: string
  gateway: Pick<ReturnType<typeof createWorkspaceTools>, "readMainActivity" | "readMainActivityLinks">
  catalog: ReturnType<typeof useWorkspaceRepositoryCatalog>
  openLink: (url: string) => Promise<void>
}) {
  const [selectedId, setSelectedId] = useState<string>()
  const [revision, setRevision] = useState(0)
  const repositories = catalog.data?.repositories ?? []
  const repository = repositories.find(item => item.id === selectedId)
    ?? repositories.find(item => item.state === "ready") ?? repositories[0]
  const activity = useToolRead(repository?.state === "ready" ? [workspaceId, repository.id] : null,
    signal => gateway.readMainActivity(repository.id, signal))
  const baseRef = activity.data?.baseRef
  const headCommit = activity.data?.commits[0]?.sha
  const linksScope = activity.status === "ready" && baseRef && headCommit
    ? [workspaceId, repository.id, baseRef, headCommit, revision] as const : null
  const hostedLinks = useToolRead(linksScope, signal => {
    if (!linksScope) throw new Error("Main activity links require a current history read.")
    const [, repositoryId, ref, head] = linksScope
    return gateway.readMainActivityLinks(repositoryId, ref, head, signal)
  })

  return <section className="mx-auto w-full max-w-[1600px] space-y-6 px-4 py-6 sm:px-8">
    <div className="flex flex-wrap items-start justify-between gap-4">
      <div className="space-y-1">
        <h1 className="text-2xl font-semibold tracking-tight">Main activity</h1>
        <p className="text-sm text-muted-foreground">Recent commits from the locally available default branch.</p>
      </div>
      <Button variant="outline" type="button" disabled={catalog.status === "loading" || activity.status === "loading"}
        onClick={() => { setRevision(current => current + 1); catalog.reload(); activity.reload() }}><RefreshCw aria-hidden />Refresh</Button>
    </div>
    {catalog.error && <p role="alert">{catalog.error.message}</p>}
    {!catalog.data && !catalog.error && <p role="status">Reading repositories...</p>}
    {catalog.data && !repository && <p role="status">This workspace has no linked repositories.</p>}
    {repository && <div className="flex min-w-0 flex-wrap items-center gap-3">
      {repositories.length > 1
        ? <Select value={repository.id} onValueChange={setSelectedId}>
          <SelectTrigger aria-label="Repository" className="max-w-full"><SelectValue /></SelectTrigger>
          <SelectContent>{repositories.map(item => <SelectItem key={item.id} value={item.id}>{item.name}</SelectItem>)}</SelectContent>
        </Select>
        : <h2 className="min-w-0 wrap-anywhere text-lg font-semibold">{repository.name}</h2>}
      {activity.data?.baseRef && <Badge variant="outline" className="max-w-full whitespace-normal">
        <GitBranch aria-hidden /><span className="wrap-anywhere">{activity.data.baseRef}</span>
      </Badge>}
    </div>}
    {repository?.state === "missing" && <p role="status">The repository checkout is missing.</p>}
    {activity.error && <p role="alert">{activity.error.message}</p>}
    {activity.status === "loading" && !activity.data && <p role="status">Reading commits...</p>}
    {linksScope && (hostedLinks.status === "idle" || hostedLinks.status === "loading") &&
      <p role="status" className="text-sm text-muted-foreground">Looking up hosted links...</p>}
    {hostedLinks.error && <p role="status" className="text-sm text-muted-foreground">Hosted links are unavailable. {hostedLinks.error.message}</p>}
    {hostedLinks.data?.incomplete && <p role="status" className="text-sm text-muted-foreground">Some hosted links are unavailable.</p>}
    {activity.data && (activity.data.commits.length
      ? <CommitTable commits={activity.data.commits} links={hostedLinks.data?.links}
        missingPullRequest={hostedLinks.status !== "ready" || !hostedLinks.data || hostedLinks.data.incomplete
          ? "Unknown" : hostedLinks.data.localOnly ? "No hosted connection" : "None verified"} openLink={openLink} />
      : <p role="status" className="wrap-anywhere">{baseRef
        ? <>{baseRef} is missing locally. Fetch the default branch. If it was renamed, run <code>git remote set-head origin --auto</code> and refresh.</>
        : "No default branch commits are available in this checkout."}</p>)}
  </section>
}
