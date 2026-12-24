import { useEffect, useEffectEvent, useId, useRef, useState, type ReactNode, type RefObject } from "react"
import { GitBranch, GitCommitHorizontal, Info, RefreshCw } from "lucide-react"
import type { CheckoutAction } from "../../contracts/epic-module.ts"
import { useToolRead } from "@epic/web-features/tool-read"
import { errorMessage } from "@epic/web-features/errors"
import { Badge } from "@epic/web-ui/components/badge"
import { Button } from "@epic/web-ui/components/button"
import { Card } from "@epic/web-ui/components/card"
import { Tooltip, TooltipContent, TooltipProvider, TooltipTrigger } from "@epic/web-ui/components/tooltip"
import { RepositoryLinking } from "./repository-linking"
import { AdoptCheckout, ConfirmCheckoutDelete, CreateWorktree, RemoveMissingWorktree } from "./worktree-operations"
import { settingsHref, worktreeHref } from "./routes"
import type { RepositoryWorktree, WorkspaceRepositoryOverview } from "./workspace-contracts"
import type { useWorkspaceRepositoryCatalog } from "./repository-catalog"
import type { createWorkspaceTools } from "./workspace-tools"

type Gateway = ReturnType<typeof createWorkspaceTools>
type Repository = WorkspaceRepositoryOverview["repositories"][number]
type Operation = WorkspaceRepositoryOverview["operations"][number]
type DeletionNotice = { outsideWorktrees?: readonly string[]; cleanupError?: string | null }

export function RepositoriesOverview({ gateway, catalog, checkoutActions }: {
  gateway: Gateway; catalog: ReturnType<typeof useWorkspaceRepositoryCatalog>; checkoutActions: readonly CheckoutAction[]
}) {
  const overviewHeading = useRef<HTMLHeadingElement>(null)
  const [revision, setRevision] = useState(0)
  const [deletion, setDeletion] = useState<DeletionNotice>()
  const failedPolls = useRef(0)
  const data = catalog.data
  const canWrite = data?.canWrite === true
  const canCheckout = data?.canCheckout === true
  const sync = useToolRead(canWrite && data?.folder ? ["workspace_repositories_sync"] : null,
    signal => gateway.syncRepositories(signal), { revision })
  const reload = useEffectEvent(catalog.reload)
  useEffect(() => {
    if (sync.status === "ready") reload()
  }, [sync.status])
  const operations = data?.operations
  useEffect(() => {
    if (catalog.status === "ready") failedPolls.current = 0
    if (catalog.status === "failed") failedPolls.current += 1
    if (catalog.status === "loading" || failedPolls.current > 6 || !operations?.some(operation => operation.state !== "failed")) return
    const poll = setTimeout(() => reload(), 1500 * Math.max(1, failedPolls.current))
    return () => clearTimeout(poll)
  }, [catalog.status, operations])

  function track(operation: Operation) {
    failedPolls.current = 0
    catalog.update(current => current && ({ ...current, operations: [...current.operations.filter(other => other.checkoutName !== operation.checkoutName), operation] }))
  }

  function refresh() {
    failedPolls.current = 0
    catalog.reload()
    setRevision(value => value + 1)
  }

  const repositories = data?.repositories ?? []
  const unlinkedOperations = data?.operations.filter(operation => !repositories.some(repository =>
    repository.checkoutName === operation.checkoutName)) ?? []
  return <TooltipProvider><section className="mx-auto w-full max-w-[1600px] space-y-6 px-4 py-6 sm:px-8">
    <div className="flex flex-wrap items-center justify-between gap-4">
      <h1 tabIndex={-1} ref={overviewHeading} className="text-2xl font-semibold tracking-tight">Overview</h1>
      <Button variant="outline" type="button" onClick={refresh} disabled={catalog.status === "loading" || sync.status === "loading"}>
        <RefreshCw aria-hidden="true" />Refresh
      </Button>
    </div>
    {catalog.error && <p role="alert">{catalog.error.message}</p>}
    {!data && !catalog.error && <p role="status">Reading repositories...</p>}
    {sync.error && <p role="alert">{sync.error.message}</p>}
    {sync.data?.skipped.map(folder => <p role="status" key={folder.checkoutName}>{folder.checkoutName}: {folder.message}</p>)}
    {deletion?.cleanupError && <p role="alert" className="text-sm">{deletion.cleanupError}</p>}
    {Boolean(deletion?.outsideWorktrees?.length) && <div role="status" className="space-y-1 text-sm">
      <p>These outside worktrees were left on disk.</p>
      <ul className="list-disc break-all pl-5">{deletion?.outsideWorktrees?.map(name => <li key={name}>{name}</li>)}</ul>
    </div>}
    {data && !data.folder && <p className="text-sm text-muted-foreground">
      Set a workspace folder to link repositories and create worktrees.{" "}
      <a href={settingsHref} className="font-medium text-primary underline underline-offset-4">Workspace settings</a>
    </p>}
    {data?.untracked.length ? <p className="break-all text-sm text-muted-foreground">
      Clones waiting to be tracked: {data.untracked.join(", ")}.
    </p> : null}
    {data && repositories.length === 0 && <p role="status">This workspace has no linked repositories.</p>}
    {repositories.map(repository => <RepositorySection key={repository.id} repository={repository} gateway={gateway}
      checkoutActions={checkoutActions} revision={revision * 2 + Number(sync.status === "ready" && sync.data?.recoveredWorktreeRemovals?.includes(repository.checkoutName) === true)}
      workspaceFolder={Boolean(data?.folder)} canWrite={canWrite} canCheckout={canCheckout} overviewHeading={overviewHeading}
      operation={data?.operations.find(operation => operation.checkoutName === repository.checkoutName)}
      onCheckoutStarted={track} onRepositoryChanged={catalog.reload} onRepositoryRemoved={notice => { setDeletion(notice); catalog.reload() }} />)}
    {data?.folder && <RepositoryLinking gateway={gateway} operations={unlinkedOperations} repositoryIds={repositories.map(repository => repository.id)}
      revision={revision} canLink={canWrite && canCheckout} onStart={operation => { track(operation); catalog.reload() }} />}
  </section></TooltipProvider>
}

function RepositorySection({ repository, gateway, checkoutActions, revision, workspaceFolder, canWrite, canCheckout, overviewHeading,
  operation, onCheckoutStarted, onRepositoryChanged, onRepositoryRemoved }: {
  repository: Repository
  gateway: Gateway
  checkoutActions: readonly CheckoutAction[]
  revision: number
  workspaceFolder: boolean
  canWrite: boolean
  canCheckout: boolean
  overviewHeading: RefObject<HTMLHeadingElement | null>
  operation?: Operation
  onCheckoutStarted: (operation: Operation) => void
  onRepositoryChanged: () => void
  onRepositoryRemoved: (result: DeletionNotice) => void
}) {
  const heading = useId()
  const repositoryHeading = useRef<HTMLHeadingElement>(null)
  const [showOutside, setShowOutside] = useState(false)
  const [busy, setBusy] = useState(false)
  const [error, setError] = useState("")
  const reads = useToolRead(repository.state === "ready" ? ["repository_worktrees_list", repository.id, repository.placement] : null,
    signal => gateway.listWorktrees(repository.id, showOutside, signal), { revision: revision * 2 + Number(showOutside) })
  const worktrees = reads.data?.worktrees ?? []
  const outsideCount = worktrees.filter(worktree => worktree.placement === "outside").length
  const visible = showOutside ? worktrees : worktrees.filter(worktree => worktree.placement !== "outside")
  const writing = busy || (operation !== undefined && operation.state !== "failed")
  const managed = repository.placement === "managed"
  const ready = repository.state === "ready"
  const canDelete = !writing && canWrite && (!managed || !ready || canCheckout)
  const deleteRepository = canDelete && <ConfirmCheckoutDelete title={`Delete ${repository.name}?`}
    description="The repository leaves this workspace. Its findings and Git evidence stay and return if it is linked again."
    label={`Delete repository ${repository.name}`} triggerText="Delete repository" onRemoved={onRepositoryRemoved} focusAfterRemoval={overviewHeading}
    remove={async confirmation => {
      const result = await gateway.deleteRepository(repository.id, confirmation)
      if (result.deleted) return result
      if (result.confirmation) {
        return { receipt: result.confirmation, remainingWork: result.localWork, outsideWorktrees: result.outsideWorktrees }
      }
      throw new Error("Epic did not delete the repository.")
    }} />

  async function update(action: () => Promise<unknown>) {
    if (writing) return
    setBusy(true)
    setError("")
    try {
      await action()
      onRepositoryChanged()
    } catch (failure) {
      setError(errorMessage(failure, "Epic could not update the repository."))
    } finally {
      setBusy(false)
    }
  }

  function deleteAction(worktree: RepositoryWorktree) {
    if (!managed || !canCheckout || writing || worktree.placement === "main") return
    const branch = worktree.branch ?? "Detached HEAD"
    if (worktree.missing) return worktree.canForget && <RemoveMissingWorktree branch={branch}
      review={signal => gateway.forgetWorktree(repository.id, worktree.id, undefined, signal)}
      remove={confirmation => gateway.forgetWorktree(repository.id, worktree.id, confirmation)}
      focusAfterRemoval={repositoryHeading} onReconcile={reads.reload}
      onRemoved={({ cleanupError }) => { setError(cleanupError ?? ""); reads.reload() }} />
    if (worktree.placement !== "managed") return
    return <ConfirmCheckoutDelete title="Delete worktree?" description={`Delete the worktree for ${worktree.branch ?? "this detached HEAD"}.`}
      label={`Delete worktree ${branch}`} focusAfterRemoval={repositoryHeading} onRemoved={reads.reload}
      remove={async confirmation => {
        const result = await gateway.removeWorktree(repository.id, worktree.id, confirmation)
        if (result.removed) return {}
        if (result.confirmation) return { receipt: result.confirmation, remainingWork: result.localWork }
        throw new Error("Epic did not remove the worktree.")
      }} />
  }

  function missingReason(worktree: RepositoryWorktree) {
    if (!worktree.missing || worktree.placement === "main") return
    if (worktree.forgetBlockedReason || worktree.statsError) return worktree.forgetBlockedReason ?? worktree.statsError
    if (!managed) return "Removal requires a managed main checkout."
    if (!canCheckout) return "Removal requires checkout permission."
    if (!worktree.canForget) return "Git has not marked this registration as stale."
  }

  return <section aria-labelledby={heading} className="space-y-3">
    <header className="flex flex-wrap items-center justify-between gap-3">
      <div className="flex min-w-0 flex-wrap items-center gap-2">
        <h2 id={heading} tabIndex={-1} ref={repositoryHeading} className="wrap-anywhere text-lg font-semibold">{repository.name}</h2>
        {repository.shortKey && <Badge variant="outline">{repository.shortKey}</Badge>}
        <Badge variant="secondary">{repository.placement === "managed" ? "Managed" : "External"}</Badge>
        {repository.state === "missing" && <Badge variant="destructive">Missing</Badge>}
      </div>
      <div className="flex min-w-0 flex-wrap items-center gap-2">
        {reads.data?.baseRef && <p className="wrap-anywhere text-sm text-muted-foreground">Default branch: <code>{reads.data.baseRef}</code></p>}
        {workspaceFolder && canCheckout && managed && ready && !writing && <CreateWorktree create={async start => {
          await gateway.createWorktree(repository.id, start)
          reads.reload()
        }} />}
        {workspaceFolder && canCheckout && !ready && repository.canClone && <Button variant="outline" type="button" size="sm"
          disabled={writing} onClick={() => void update(async () => onCheckoutStarted(await gateway.cloneRepository(repository.id)))}>Clone again</Button>}
        {canWrite && repository.canAdopt && <AdoptCheckout disabled={writing}
          check={signal => gateway.checkAdoption(repository.id, signal)}
          adopt={() => gateway.adoptRepository(repository.id)} onAdopted={onRepositoryChanged} />}
        {deleteRepository}
      </div>
    </header>
    {operation && <p role={operation.state === "failed" ? "alert" : "status"} className="text-sm">
      {operation.error ?? (operation.state === "cloning" ? "Cloning..." : "Linking...")}
    </p>}
    {error && <p role="alert" className="text-sm">{error}</p>}
    {reads.error && <p role="alert" className="text-sm">{reads.error.message}</p>}
    {!reads.data && !reads.error && repository.state === "ready" && <p role="status" className="text-sm text-muted-foreground">Reading worktrees...</p>}
    {visible.length > 0 && <Card className="@container gap-0 rounded-xl py-0 shadow-none">
      <ul aria-label={repository.name + " worktrees"} className="divide-y">
        {visible.map(worktree => <WorktreeItem key={worktree.id} worktree={worktree} repositoryId={repository.id}
          checkoutActions={checkoutActions} deleteAction={deleteAction(worktree)} missingReason={missingReason(worktree)} />)}
      </ul>
    </Card>}
    {outsideCount > 0 && <Button type="button" variant="ghost" size="sm" aria-expanded={showOutside} onClick={() => setShowOutside(value => !value)}>
      {showOutside ? "Hide outside worktrees" : `Show ${outsideCount} more`}
    </Button>}
    {reads.data?.truncated && <p className="text-sm text-muted-foreground">Showing the first 50 worktrees.</p>}
  </section>
}

function WorktreeItem({ worktree, repositoryId, checkoutActions, deleteAction, missingReason }: {
  worktree: RepositoryWorktree; repositoryId: string; checkoutActions: readonly CheckoutAction[]; deleteAction?: ReactNode; missingReason?: string | null
}) {
  const lastCommit = worktree.lastCommit ? new Date(worktree.lastCommit) : null
  const commitTime = lastCommit && !Number.isNaN(lastCommit.getTime())
    ? <time dateTime={lastCommit.toISOString()}>{lastCommit.toLocaleString(undefined, { dateStyle: "medium", timeStyle: "short" })}</time>
    : worktree.lastCommit
  const hasMetrics = worktree.changedFiles != null || worktree.addedLines != null || worktree.deletedLines != null
    || worktree.commitsAhead != null || (worktree.uncommitted ?? 0) > 0
  const navigation = checkoutActions.flatMap(action => {
    const destination = action.href({ repositoryId, branch: worktree.branch })
    return destination ? [{ action, destination }] : []
  })
  const BranchIcon = worktree.branch === null ? GitCommitHorizontal : GitBranch
  return <li className="grid grid-cols-[auto_minmax(0,1fr)] items-start gap-x-3 gap-y-1 px-4 py-3 @lg:grid-cols-[auto_minmax(0,1fr)_auto]">
    <BranchIcon className="mt-0.5 size-4 text-primary" aria-hidden />
    <div className="min-w-0 space-y-1">
      <div className="flex flex-wrap items-baseline gap-x-2 gap-y-1">
        <h3 className="min-w-0 wrap-anywhere text-base leading-snug font-semibold">{worktree.branch ?? "Detached HEAD"}</h3>
        {worktree.placement === "main" && <Badge variant="outline">Main checkout</Badge>}
        {worktree.placement === "outside" && <Badge variant="outline">Outside workspace</Badge>}
        {worktree.missing && <Badge variant="destructive">Missing</Badge>}
      </div>
      {!worktree.missing && (commitTime || worktree.author) && <p className="wrap-anywhere text-sm text-muted-foreground">
        {commitTime && <><span className="sr-only">Last commit </span>{commitTime}</>}
        {commitTime && worktree.author && <span aria-hidden> · </span>}
        {worktree.author && <><span className="sr-only">by </span>{worktree.author}</>}
      </p>}
      {!worktree.missing && hasMetrics && <dl aria-label="Worktree metrics" className="flex flex-wrap gap-x-4 gap-y-1 text-xs text-muted-foreground">
        <WorktreeStat label="Changed files">{worktree.changedFiles ?? "Unavailable"}</WorktreeStat>
        <WorktreeStat label="Lines">{worktree.addedLines == null || worktree.deletedLines == null ? "Unavailable"
          : <><span className="text-emerald-700 dark:text-emerald-300" aria-label={worktree.addedLines + " added"}>+{worktree.addedLines}</span>{" "}
            <span className="text-rose-700 dark:text-rose-300" aria-label={worktree.deletedLines + " deleted"}>-{worktree.deletedLines}</span></>}
        </WorktreeStat>
        <WorktreeStat label="Commits">{worktree.commitsAhead ?? "Unavailable"}</WorktreeStat>
        {(worktree.uncommitted ?? 0) > 0 && <WorktreeStat label="Uncommitted">{worktree.uncommitted}</WorktreeStat>}
      </dl>}
      {worktree.missing && <p className="wrap-anywhere text-sm text-muted-foreground">{missingReason ?? "Worktree statistics are unavailable."}</p>}
      {!worktree.missing && (worktree.statsError || (!hasMetrics && !commitTime && !worktree.author)) &&
        <p className="wrap-anywhere text-sm text-muted-foreground">{worktree.statsError ?? "Worktree statistics are unavailable."}</p>}
    </div>
    {(!worktree.missing || navigation.length > 0 || deleteAction) &&
      <div aria-label="Worktree actions" role="group" className="col-start-2 grid grid-cols-[2rem_minmax(2rem,max-content)_2rem] items-center gap-1 justify-self-start @lg:col-start-3 @lg:row-start-1 @lg:self-center">
        {!worktree.missing && <Tooltip><TooltipTrigger asChild><Button asChild size="icon-sm" variant="ghost" className="col-start-1 row-start-1">
          <a href={worktreeHref(repositoryId, worktree.id)} aria-label="Details"><Info aria-hidden /></a>
        </Button></TooltipTrigger><TooltipContent>Details</TooltipContent></Tooltip>}
        <div className="col-start-2 row-start-1 flex items-center gap-1">
          {navigation.map(({ action, destination }) => <Tooltip key={action.label}>
            <TooltipTrigger asChild><Button asChild size={action.icon ? "icon-sm" : "sm"} variant="ghost">
              <a href={destination} aria-label={action.label}>{action.icon ?? action.label}</a>
            </Button></TooltipTrigger><TooltipContent>{action.label}</TooltipContent>
          </Tooltip>)}
        </div>
        <div className="col-start-3 row-start-1">{deleteAction}</div>
      </div>}
  </li>
}

function WorktreeStat({ label, children }: { label: string; children: ReactNode }) {
  return <div className="flex min-w-0 flex-wrap items-baseline gap-x-1.5">
    <dt>{label}</dt>
    <dd className="min-w-0 wrap-anywhere font-medium tabular-nums text-card-foreground">{children}</dd>
  </div>
}
