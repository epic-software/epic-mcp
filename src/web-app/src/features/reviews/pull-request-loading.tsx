import { pullRequestsHref } from "./routes"
import { ArrowLeft, FileCode2, GitCommitHorizontal, GitPullRequest } from "lucide-react"

import { Button } from "@epic/web-ui/components/button"
import { Card, CardContent, CardHeader, CardTitle } from "@epic/web-ui/components/card"
import { Skeleton } from "@epic/web-ui/components/skeleton"
import { Spinner } from "@epic/web-ui/components/spinner"
import type { PullRequestIdentity } from "./review-contracts"

export function PullRequestLoading({ identity, repositoryName, title }: {
  identity: PullRequestIdentity
  repositoryName?: string
  title?: string | null
}) {
  const reference = identity.reference.replace(/^number:/, "#").replace(/^external:/, "")

  return <div className="mx-auto w-full max-w-[1600px] space-y-7 px-4 py-7 sm:px-8">
    <header className="space-y-4">
      <Button variant="ghost" size="sm" asChild className="-ml-2"><a href={pullRequestsHref}><ArrowLeft />Pull requests</a></Button>
      <div className="space-y-3">
        <div className="flex min-w-0 flex-wrap items-center gap-2 text-sm text-muted-foreground">
          <GitPullRequest aria-hidden="true" className="size-4 shrink-0 text-primary" />
          {repositoryName && <span className="break-words">{repositoryName}</span>}
          <span className="break-all font-mono">{reference}</span>
        </div>
        <h1 className="max-w-5xl break-words text-2xl leading-[1.1] font-semibold tracking-[-0.045em] sm:text-3xl">{title?.trim() || "Pull request"}</h1>
        <div aria-hidden="true" className="space-y-3">
          <Skeleton className="h-4 w-36 bg-muted" />
          <div className="flex gap-2"><Skeleton className="h-7 w-32 bg-muted" /><Skeleton className="h-7 w-24 bg-muted" /></div>
        </div>
      </div>
    </header>
    <div role="status" className="flex items-center gap-3 rounded-lg border bg-card px-4 py-3 text-sm">
      <Spinner aria-hidden="true" className="shrink-0 text-primary" />
      <div><p className="font-medium">Retrieving pull request</p><p className="text-xs text-muted-foreground">Loading details, files, commits and reviewer decisions.</p></div>
    </div>
    <div aria-hidden="true" className="grid items-start gap-6 xl:grid-cols-[minmax(0,1fr)_19rem]">
      <div className="min-w-0 space-y-7">
        <div className="flex flex-wrap gap-5 border-b pb-3 text-sm text-muted-foreground"><span>Overview</span><span>Files changed</span><span>Commits</span></div>
        <Card className="shadow-none">
          <CardHeader><CardTitle>Description</CardTitle></CardHeader>
          <CardContent className="space-y-3"><Skeleton className="h-4 w-full bg-muted" /><Skeleton className="h-4 w-11/12 bg-muted" /><Skeleton className="h-4 w-4/5 bg-muted" /><Skeleton className="h-4 w-2/3 bg-muted" /></CardContent>
        </Card>
        <div className="space-y-4">
          <p className="text-sm font-medium">Files and commits</p>
          <div className="divide-y rounded-lg border bg-card px-4">
            {[0, 1, 2].map(row => <div key={row} className="flex items-center gap-3 py-4">
              <FileCode2 className="size-4 shrink-0 text-muted-foreground" /><Skeleton className="h-3 w-2/3 bg-muted" /><Skeleton className="ml-auto h-3 w-8 bg-muted" />
            </div>)}
            <div className="flex items-center gap-3 py-4"><GitCommitHorizontal className="size-4 shrink-0 text-muted-foreground" /><Skeleton className="h-3 w-1/2 bg-muted" /></div>
          </div>
        </div>
      </div>
      <Card className="gap-5 rounded-2xl shadow-none">
        <CardHeader><CardTitle>Reviewers and checks</CardTitle><Skeleton className="mt-2 h-6 w-2/3 bg-muted" /></CardHeader>
        <CardContent className="space-y-5">
          {[0, 1].map(row => <div key={row} className="flex items-center gap-3"><Skeleton className="size-8 shrink-0 rounded-full bg-muted" /><Skeleton className="h-3 w-1/2 bg-muted" /></div>)}
          <div className="space-y-4 border-t pt-5"><Skeleton className="h-3 w-full bg-muted" /><Skeleton className="h-3 w-4/5 bg-muted" /><Skeleton className="h-3 w-2/3 bg-muted" /></div>
        </CardContent>
      </Card>
    </div>
  </div>
}
