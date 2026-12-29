import type { ReactNode } from "react"
import { GitBranch, GitCommitHorizontal } from "lucide-react"
import { useToolRead } from "@epic/web-ui/tool-read"
import { Badge } from "@epic/web-ui/components/badge"
import type { RepositoryChangeList, RepositoryWorktree, RepositoryWorktrees, WorkspaceChangesGateway } from "./workspace-contracts"

/** The worktree a Changes page shows, with the read that supplies its statistics. */
export interface WorktreeSource {
  id: string
  listWorktrees: (signal: AbortSignal) => Promise<RepositoryWorktrees>
}

/** What the last read found at HEAD, with the page refresh it belongs to. Without changes, Git could not read it. */
export interface WorktreeHead {
  refresh: number
  changes?: RepositoryChangeList
}

export function WorktreeSummary({ gateway, repositoryId, worktree, head: read }: {
  gateway: WorkspaceChangesGateway; repositoryId: string; worktree: WorktreeSource; head?: WorktreeHead
}) {
  const head = read?.changes
  // The statistics follow the head, so one summary never shows the head of one read with the statistics of another.
  const list = useToolRead(read ? ["repository_worktrees_list", repositoryId, worktree.id, read.refresh, head?.branch, head?.headCommit] : null,
    worktree.listWorktrees)
  const headCommit = head?.headCommit ?? null
  const commits = useToolRead(headCommit ? ["repository_commits_list", repositoryId, headCommit] : null,
    signal => gateway.listRepositoryCommits(repositoryId, headCommit ?? undefined, signal), { revision: read?.refresh })
  const subject = commits.data?.find(commit => commit.sha === headCommit)?.subject
  const row = list.data?.worktrees.find(tree => tree.id === worktree.id)
  const branch = head ? head.branch : row?.branch
  const BranchIcon = branch === null ? GitCommitHorizontal : GitBranch
  return <section aria-label="Worktree" className="space-y-2 rounded-lg border bg-card p-4">
    <div className="flex min-w-0 flex-wrap items-center gap-x-2 gap-y-1">
      <BranchIcon className="size-4 shrink-0 text-primary" aria-hidden />
      <h2 className="min-w-0 wrap-anywhere text-base leading-snug font-semibold">{branch === undefined ? "Worktree" : branch ?? "Detached HEAD"}</h2>
      {row?.placement === "main" && <Badge variant="outline">Main checkout</Badge>}
      {row?.placement === "outside" && <Badge variant="outline">Outside workspace</Badge>}
      {row?.missing && <Badge variant="destructive">Missing</Badge>}
    </div>
    {head && <p className="flex min-w-0 flex-wrap items-baseline gap-x-2 gap-y-1 text-sm">
      <span className="sr-only">Head commit </span>
      <code className="font-mono text-xs text-muted-foreground" title={headCommit ?? undefined}>{headCommit?.slice(0, 8) ?? "No commits yet"}</code>
      {subject && <span className="min-w-0 wrap-anywhere">{subject}</span>}
    </p>}
    {list.error ? <p role="alert" className="text-sm">{list.error.message}</p>
      : !list.data ? <p role="status" className="text-sm text-muted-foreground">Reading worktree statistics...</p>
      : !row ? <p className="text-sm text-muted-foreground">Epic no longer lists this worktree. Refresh to read it again.</p>
      : <WorktreeFacts worktree={row} baseRef={list.data.baseRef} />}
  </section>
}

function WorktreeFacts({ worktree, baseRef }: { worktree: RepositoryWorktree; baseRef: string | null }) {
  if (worktree.missing) return <p className="wrap-anywhere text-sm text-muted-foreground">
    {worktree.statsError ?? "The worktree folder is missing, so Git cannot read it."}
  </p>
  return <div className="space-y-1">
    <dl aria-label="Worktree statistics" className="flex flex-wrap gap-x-5 gap-y-1 text-sm text-muted-foreground">
      {baseRef && <WorktreeStat label="Default branch"><code className="font-mono text-xs">{baseRef}</code></WorktreeStat>}
      {worktree.commitsAhead != null && <WorktreeStat label="Commits">{worktree.commitsAhead}</WorktreeStat>}
      {worktree.changedFiles != null && <WorktreeStat label="Changed files">{worktree.changedFiles}</WorktreeStat>}
      {worktree.addedLines != null && worktree.deletedLines != null && <WorktreeStat label="Lines">
        <LineCounts added={worktree.addedLines} deleted={worktree.deletedLines} />
      </WorktreeStat>}
      {worktree.uncommitted != null && <WorktreeStat label="Uncommitted">{worktree.uncommitted}</WorktreeStat>}
      {worktree.lastCommit && <WorktreeStat label="Last commit">
        <CommitTime value={worktree.lastCommit} />{worktree.author && <><span className="sr-only"> by</span><span aria-hidden> · </span>{worktree.author}</>}
      </WorktreeStat>}
    </dl>
    {worktree.statsError && <p className="wrap-anywhere text-sm text-muted-foreground">{worktree.statsError}</p>}
  </div>
}

export function WorktreeStat({ label, children }: { label: string; children: ReactNode }) {
  return <div className="flex min-w-0 flex-wrap items-baseline gap-x-1.5">
    <dt>{label}</dt>
    <dd className="min-w-0 wrap-anywhere font-medium tabular-nums text-card-foreground">{children}</dd>
  </div>
}

export function LineCounts({ added, deleted }: { added: number; deleted: number }) {
  return <><span className="text-emerald-700 dark:text-emerald-300" aria-label={`${added} added`}>+{added}</span>{" "}
    <span className="text-rose-700 dark:text-rose-300" aria-label={`${deleted} deleted`}>-{deleted}</span></>
}

/** Shows Git's commit time in the reader's locale, or Git's own text when it does not parse. */
export function CommitTime({ value }: { value: string }) {
  const date = new Date(value)
  if (Number.isNaN(date.getTime())) return value
  return <time dateTime={date.toISOString()}>{date.toLocaleString(undefined, { dateStyle: "medium", timeStyle: "short" })}</time>
}
