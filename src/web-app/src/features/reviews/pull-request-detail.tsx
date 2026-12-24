import { useModelContext } from "@epic/web-ui/components/model-context"
import { workspacePageContext } from "./model-context"
import { useToolRead } from "@epic/web-features/tool-read"
import { useEffect, useRef, useState, type ReactNode } from "react"
import type { PageContext } from "../../contracts/epic-module.ts"
import { errorMessage } from "@epic/web-features/errors"
import { navigateHash } from "@epic/web-ui/router"
import { pullRequestsHref } from "./routes"
import { AlertTriangle, ArrowLeft, ArrowRight, CheckCircle2, ChevronRight, Clock3, GitBranch, GitCommitHorizontal, GitPullRequest, MessageSquare } from "lucide-react"
import { Markdown } from "@epic/web-ui/components/markdown"

import { ProviderLink } from "@epic/web-ui/components/provider-link"
import { PullRequestLoading } from "./pull-request-loading.tsx"
import { Alert, AlertDescription, AlertTitle } from "@epic/web-ui/components/alert"
import { Badge } from "@epic/web-ui/components/badge"
import { Button } from "@epic/web-ui/components/button"
import { Card, CardContent, CardFooter, CardHeader, CardTitle } from "@epic/web-ui/components/card"
import { Collapsible, CollapsibleContent, CollapsibleTrigger } from "@epic/web-ui/components/collapsible"
import { Separator } from "@epic/web-ui/components/separator"
import { Tabs, TabsContent, TabsList, TabsTrigger, reviewTabClass, reviewTabCountClass, reviewTabListClass } from "@epic/web-ui/components/tabs"
import type { PullRequestIdentity, RepositoryPullRequestDetail } from "./review-contracts"
import type { WorkspaceReviewGateway, ReviewWorktreeCommands } from "./review-gateway"
import { loadPullRequestDetail, type PullRequestSelection } from "./pull-request-loading"
import { formatReviewDate } from "./finding-navigation"
import { lineTotals, pullRequestReviewState, reviewerVote } from "./pull-request-detail"

const tones = {
  warning: "border-amber-500/25 bg-amber-500/10 text-foreground [&>svg]:text-amber-600 dark:[&>svg]:text-amber-300",
  success: "border-emerald-500/25 bg-emerald-500/10 text-foreground [&>svg]:text-emerald-600 dark:[&>svg]:text-emerald-300",
  neutral: "border-border bg-muted/30 text-foreground [&>svg]:text-muted-foreground",
}

function LineCount({ value, kind, sign }: { value: number | null; kind: string; sign: string }) {
  return <span aria-label={value === null ? `${kind} line count unavailable` : `${value} lines ${kind}`}
    title={value === null ? "Line count unavailable" : undefined}
    className={`font-mono text-xs tabular-nums ${kind === "added" ? "text-emerald-700 dark:text-emerald-300" : kind === "modified" ? "text-amber-700 dark:text-amber-300" : "text-rose-700 dark:text-rose-300"}`}>
    {value === null ? "?" : `${sign}${value}`}
  </span>
}

function PullRequestDetailContent({ detail, openLink, worktreeAction }: {
  detail: RepositoryPullRequestDetail
  openLink: WorkspaceReviewGateway["openExternalLink"]
  worktreeAction?: ReactNode
}) {
  const data = detail.details
  const pull = data.summary
  const state = pullRequestReviewState(data)
  const totals = lineTotals(data.changes)
  const StatusIcon = state.tone === "warning" ? AlertTriangle : state.tone === "success" ? CheckCircle2 : Clock3

  return <div className="mx-auto w-full max-w-[1600px] space-y-7 px-4 py-7 sm:px-8">
    <header className="space-y-4">
      <Button variant="ghost" size="sm" asChild className="-ml-2"><a href={pullRequestsHref}><ArrowLeft />Pull requests</a></Button>
      <div className="flex flex-wrap items-start justify-between gap-4">
        <div className="min-w-0 space-y-3">
          <div className="flex flex-wrap items-center gap-2 text-sm text-muted-foreground">
            <GitPullRequest aria-hidden="true" className="size-4 text-primary" /><span>{detail.repositoryName}</span>
            <span className="font-mono">{pull.number === null ? pull.externalReference : `#${pull.number}`}</span>
            {pull.status && <Badge variant="outline">{pull.status}</Badge>}
            {pull.isDraft && <Badge variant="secondary">Draft</Badge>}
          </div>
          <h1 className="max-w-5xl break-words text-2xl font-semibold tracking-tight sm:text-3xl">{pull.title ?? "Pull request"}</h1>
          <p className="text-sm text-muted-foreground">By {data.createdBy}</p>
          <div className="flex min-w-0 flex-wrap items-center gap-2 text-xs text-muted-foreground">
            <GitBranch aria-hidden="true" className="size-3.5 shrink-0" />
            <code className="max-w-full break-all rounded-md border bg-muted/40 px-2 py-1">{data.sourceBranch}</code>
            <ArrowRight aria-label="into" className="size-3.5 shrink-0" />
            <code className="max-w-full break-all rounded-md border bg-muted/40 px-2 py-1">{data.targetBranch}</code>
          </div>
        </div>
        <div className="flex flex-wrap gap-2">
          {pull.webUrl && <ProviderLink url={pull.webUrl} openLink={openLink}>Open pull request</ProviderLink>}
          {worktreeAction}
        </div>
      </div>
    </header>
    <div className="grid items-start gap-6 xl:grid-cols-[minmax(0,1fr)_19rem]">
      <div className="min-w-0 space-y-7">
        <Alert className={tones[state.tone]}><StatusIcon aria-hidden="true" /><AlertTitle>{state.title}</AlertTitle>
          <AlertDescription className="text-foreground/85">{state.message}</AlertDescription></Alert>
        <Tabs defaultValue="overview">
          <TabsList aria-label="Pull request sections" className={reviewTabListClass}>
            <TabsTrigger value="overview" className={reviewTabClass}>Overview</TabsTrigger>
            <TabsTrigger value="files" className={reviewTabClass}>
              Files changed <span className={reviewTabCountClass}>{data.changes.length}</span>
            </TabsTrigger>
            <TabsTrigger value="commits" className={reviewTabClass}>
              Commits <span className={reviewTabCountClass}>{data.commits.length}</span>
            </TabsTrigger>
          </TabsList>
          <TabsContent value="overview">
            <Card className="shadow-none">
              <CardHeader><CardTitle><h2>Description</h2></CardTitle></CardHeader>
              <CardContent className="space-y-2">
                <Markdown markdown={data.description ?? ""} emptyMessage="No description provided." openLink={openLink} />
              </CardContent>
            </Card>
          </TabsContent>
          <TabsContent value="files" className="space-y-4">
            <div className="flex items-center justify-between gap-3"><h2 className="text-base font-semibold">Files changed</h2><span className="text-xs text-muted-foreground">{data.changes.length} files</span></div>
            <Card className="gap-0 overflow-hidden rounded-xl py-0 shadow-none">
              <div className="grid grid-cols-[minmax(0,1fr)_3rem_3.5rem_3.5rem] gap-2 border-b bg-muted/40 px-3 py-3 text-[11px] text-muted-foreground sm:gap-4 sm:px-5">
                <span>File</span><span className="text-right">Added</span><span className="text-right">Modified</span><span className="text-right">Removed</span>
              </div>
              {data.changes.length === 0 ? <p className="p-5 text-sm text-muted-foreground">No changed files were returned.</p> : data.changes.map(change =>
                <Collapsible key={change.path} className="border-b last:border-b-0">
                  <CollapsibleTrigger className="group grid w-full grid-cols-[minmax(0,1fr)_3rem_3.5rem_3.5rem] items-center gap-2 px-3 py-4 text-left outline-none transition-colors hover:bg-muted/40 focus-visible:bg-accent focus-visible:ring-2 focus-visible:ring-inset focus-visible:ring-ring sm:gap-4 sm:px-5">
                    <span className="flex min-w-0 items-start gap-2"><ChevronRight aria-hidden="true" className="mt-0.5 size-3.5 shrink-0 text-muted-foreground transition-transform group-data-[state=open]:rotate-90" /><span className="break-all font-mono text-xs leading-relaxed">{change.path.replace(/^\//, "")}</span></span>
                    <span className="text-right"><LineCount value={change.addedLines} kind="added" sign="+" /></span>
                    <span className="text-right"><LineCount value={change.modifiedLines} kind="modified" sign="~" /></span>
                    <span className="text-right"><LineCount value={change.removedLines} kind="removed" sign="-" /></span>
                  </CollapsibleTrigger>
                  <CollapsibleContent className="space-y-2 border-t bg-muted/20 px-6 py-4 text-sm">
                    <Badge variant="outline">{change.changeType}</Badge>
                    {change.webUrl && <ProviderLink url={change.webUrl} openLink={openLink} variant="link">Open file diff</ProviderLink>}
                  </CollapsibleContent>
                </Collapsible>)}
              {data.changes.length > 0 && <div className="grid grid-cols-[minmax(0,1fr)_3rem_3.5rem_3.5rem] gap-2 border-t bg-muted/30 px-3 py-4 sm:gap-4 sm:px-5">
                <span className="text-xs font-medium">Total lines</span>
                <span className="text-right"><LineCount value={totals.added} kind="added" sign="+" /></span>
                <span className="text-right"><LineCount value={totals.modified} kind="modified" sign="~" /></span>
                <span className="text-right"><LineCount value={totals.removed} kind="removed" sign="-" /></span>
              </div>}
            </Card>
            {data.changes.some(change => change.addedLines === null) && <p className="text-xs text-muted-foreground">? means a text line count is unavailable, for example for a binary file.</p>}
          </TabsContent>
          <TabsContent value="commits">
            <Card className="gap-0 py-0 shadow-none">
              {data.commits.length === 0 ? <p className="p-5 text-sm text-muted-foreground">No commits were returned.</p> : data.commits.map(commit =>
                <div key={commit.id} className="flex min-w-0 gap-3 border-b p-4 last:border-b-0"><GitCommitHorizontal aria-hidden="true" className="mt-0.5 size-4 shrink-0 text-muted-foreground" />
                  <div className="min-w-0 space-y-1"><p className="break-words text-sm font-medium">{commit.comment}</p><p className="text-xs text-muted-foreground">{commit.author} · <code>{commit.id.slice(0, 8)}</code></p></div></div>)}
            </Card>
          </TabsContent>
        </Tabs>
        <section id="pull-request-requirements" className="scroll-mt-6 space-y-4" aria-labelledby="requirements-title">
          <h2 id="requirements-title" className="text-base font-semibold">Review requirements</h2>
          <p className="text-sm text-muted-foreground">{state.required === null ? "No minimum approval policy was returned." : `${state.required} ${state.required === 1 ? "approval is" : "approvals are"} required.`} Required reviewers must approve independently.</p>
          <Card className="gap-0 py-0 shadow-none">
            {data.reviewers.length === 0 ? <p className="p-5 text-sm text-muted-foreground">No reviewers are assigned.</p> : data.reviewers.map((reviewer, index) =>
              <div key={index} className="flex flex-wrap items-center justify-between gap-3 border-b p-4 last:border-b-0">
                <div className="flex min-w-0 items-center gap-3"><span aria-hidden="true" className="flex size-8 shrink-0 items-center justify-center rounded-full border bg-muted text-xs font-medium">{reviewer.displayName.split(" ").map(name => name[0]).slice(0, 2).join("")}</span>
                  <span className="break-words text-sm">{reviewer.displayName}</span>{reviewer.isRequired && <Badge variant="outline" className="text-[10px]">Required</Badge>}</div>
                <span className={`text-xs ${reviewer.vote >= 5 ? "text-emerald-700 dark:text-emerald-300" : reviewer.vote < 0 ? "text-rose-700 dark:text-rose-300" : "text-muted-foreground"}`}>{reviewerVote(reviewer.vote)}</span>
              </div>)}
          </Card>
          {data.policies.length > 0 && <Card className="gap-0 py-0 shadow-none">{data.policies.map((policy, index) =>
            <div key={index} className="flex flex-wrap items-center justify-between gap-3 border-b p-4 last:border-b-0">
              <span className="text-sm">{policy.name}{!policy.isBlocking && <span className="ml-2 text-xs text-muted-foreground">Optional</span>}{policy.note && <span className="ml-2 text-xs text-muted-foreground">{policy.note}</span>}</span>
              <Badge variant="outline">{policy.status}</Badge>
            </div>)}</Card>}
        </section>
      </div>
      <Card className="gap-5 rounded-2xl shadow-none xl:sticky xl:top-6" aria-label="Pull request summary">
        <CardHeader className="gap-3 px-5">
          <p className={`flex items-center gap-2 text-xs font-medium ${state.tone === "warning" ? "text-amber-700 dark:text-amber-300" : state.tone === "success" ? "text-emerald-700 dark:text-emerald-300" : "text-muted-foreground"}`}><StatusIcon aria-hidden="true" className="size-4" />{state.title}</p>
          <CardTitle className="text-xl">{state.required === null ? `${state.approved} approvals` : `${state.approved} of ${state.required} approvals`}</CardTitle>
          <p className="text-sm leading-relaxed text-muted-foreground">{state.pending.length ? `${state.pending.map(person => person.displayName).join(", ")}: review pending.` : "See reviewer decisions below."}</p>
        </CardHeader>
        <CardContent className="space-y-5 px-5">
          <dl className="grid grid-cols-2 gap-3">
            {[["Commits", data.commits.length], ["Files changed", data.changes.length]].map(([label, value]) => <div key={label} className="space-y-2 rounded-lg bg-muted/60 p-3"><dt className="text-xs text-muted-foreground">{label}</dt><dd className="text-lg font-semibold tabular-nums">{value}</dd></div>)}
          </dl>
          <dl className="grid grid-cols-3 gap-3">
            {[["Added", totals.added, "+"], ["Modified", totals.modified, "~"], ["Removed", totals.removed, "-"]].map(([label, value, sign]) => <div key={label} className="space-y-2"><dt className="text-xs text-muted-foreground">{label}</dt><dd><LineCount value={value as number | null} kind={(label as string).toLowerCase()} sign={sign as string} /></dd></div>)}
          </dl>
          <Separator />
          <dl className="space-y-3 text-xs">
            <div className="flex justify-between gap-3"><dt className="text-muted-foreground">Required checks</dt><dd className="text-right font-medium">{state.checks.length ? `${state.passed} / ${state.checks.length} passed` : "None reported"}</dd></div>
            <div className="flex justify-between gap-3"><dt className="text-muted-foreground">Conflicts</dt><dd className="text-right font-medium">{state.conflicts ? "Detected" : data.mergeStatus === "Succeeded" ? "None" : "Not confirmed"}</dd></div>
            <div className="flex justify-between gap-3"><dt className="text-muted-foreground">Conversations</dt><dd className="text-right font-medium">{data.activeThreads ? `${data.activeThreads} unresolved` : data.resolvedThreads ? "All resolved" : "None"}</dd></div>
          </dl>
          {state.tone === "warning" && <Alert className={tones.warning}><AlertTitle className="text-xs">{state.pending.length ? "Required review pending" : state.title}</AlertTitle><AlertDescription className="text-xs text-foreground/85">{state.message}</AlertDescription></Alert>}
        </CardContent>
        <CardFooter className="flex-col items-stretch gap-3 px-5">
          {pull.webUrl && <ProviderLink url={pull.webUrl} openLink={openLink} variant="default">Open pull request</ProviderLink>}
          <Button variant="link" size="sm" onClick={() => document.getElementById("pull-request-requirements")?.scrollIntoView({ behavior: "smooth", block: "start" })}>Review requirements</Button>
          <p className="flex items-center justify-center gap-1.5 text-xs text-muted-foreground">
            <MessageSquare aria-hidden="true" className="size-3.5 shrink-0" />
            {data.commentCount} {data.commentCount === 1 ? "comment" : "comments"}
          </p>
          <p className="text-center text-[11px] text-muted-foreground">Observed {formatReviewDate(pull.observedAtUtc)} UTC</p>
        </CardFooter>
      </Card>
    </div>
  </div>
}

export function PullRequestDetailPage({ gateway, worktrees, repositoryId, identity, selection, checkoutDetails, holdWorkspaceSelection }: {
  gateway: WorkspaceReviewGateway
  worktrees?: ReviewWorktreeCommands
  repositoryId: string
  identity: PullRequestIdentity
  selection?: PullRequestSelection
  checkoutDetails?: PageContext["checkoutDetails"]
  holdWorkspaceSelection?: PageContext["holdWorkspaceSelection"]
}) {
  const { data: detail, error, reload } = useToolRead(["reviews_pull_request_detail", repositoryId, identity],
    signal => loadPullRequestDetail(gateway, repositoryId, identity, selection?.summary.isLocal === false, signal))
  useModelContext("page", workspacePageContext({ pageId: "repositories",
    pullRequest: { repositoryId, identity, repositoryName: detail?.repositoryName ?? selection?.repositoryName,
      title: detail?.details.summary.title ?? selection?.summary.title },
  }))
  if (error) return <div className="m-auto w-full max-w-lg space-y-4 p-6"><Alert variant="destructive"><AlertTriangle /><AlertTitle>Could not open pull request</AlertTitle><AlertDescription>{error.message}</AlertDescription></Alert><div className="flex gap-2"><Button variant="outline" onClick={reload}>Try again</Button><Button variant="ghost" asChild><a href={pullRequestsHref}>Back to pull requests</a></Button></div></div>
  if (!detail) return <PullRequestLoading identity={identity} repositoryName={selection?.repositoryName} title={selection?.summary.title} />
  const worktreeAction = detail.canOpenWorktree && checkoutDetails && worktrees ? <OpenWorktree key={JSON.stringify([repositoryId, identity])}
    open={signal => {
      const work = worktrees.openPullRequestWorktree(repositoryId, identity, signal)
      return holdWorkspaceSelection ? holdWorkspaceSelection(work) : work
    }}
    navigate={id => navigateHash(checkoutDetails(repositoryId, id))} />
    : detail.worktreeUnavailableReason && <p className="text-sm text-muted-foreground">{detail.worktreeUnavailableReason}</p>
  return <PullRequestDetailContent detail={detail} openLink={gateway.openExternalLink} worktreeAction={worktreeAction} />
}

function OpenWorktree({ open, navigate }: {
  open: (signal: AbortSignal) => Promise<{ id: string }>
  navigate: (id: string) => void
}) {
  const active = useRef(false)
  const pending = useRef(false)
  const [busy, setBusy] = useState(false)
  const [error, setError] = useState("")
  useEffect(() => {
    active.current = true
    return () => { active.current = false }
  }, [])

  async function create() {
    if (pending.current) return
    pending.current = true
    const controller = new AbortController()
    setBusy(true)
    setError("")
    try {
      const worktree = await open(controller.signal)
      if (active.current) navigate(worktree.id)
    } catch (failure) {
      setError(errorMessage(failure, "Epic could not open the pull request in a worktree."))
    } finally {
      pending.current = false
      setBusy(false)
    }
  }

  return <div className="space-y-2">
    <Button type="button" variant="outline" disabled={busy} onClick={() => void create()}>
      {busy ? "Opening worktree..." : "Open in worktree"}
    </Button>
    {error && <p role="alert" className="max-w-sm text-sm">{error}</p>}
  </div>
}
