import { useModelContext } from "@epic/web-ui/components/model-context"
import { useToolRead } from "@epic/web-ui/tool-read"
import { useCallback, useEffect, useLayoutEffect, useState } from "react"
import { GitBranch, RefreshCw } from "lucide-react"

import { CommitCombobox } from "./commit-combobox"
import { ChangedFilesTree } from "./changed-files-tree"
import { patchRows, type ChangesNavigation } from "./repository-changes"
import { WorktreeSummary, type WorktreeHead, type WorktreeSource } from "./worktree-summary"
import { Badge } from "@epic/web-ui/components/badge"
import { Button } from "@epic/web-ui/components/button"
import { Select, SelectContent, SelectItem, SelectTrigger, SelectValue } from "@epic/web-ui/components/select"
import type { ChangedFile, ChangeLayer, RepositoryChangeList, RepositoryCommit, RepositoryComparison, RepositoryPatch, WorkspaceChangesGateway } from "./workspace-contracts"
import type { WorkspaceRepositoryIdentity } from "@epic/web-ui/contracts"
import { cn } from "@epic/web-ui/utils"

type Filter = "all" | "staged" | "unstaged"

const filters = [
  { id: "all", label: "All" },
  { id: "staged", label: "Staged" },
  { id: "unstaged", label: "Unstaged" },
] as const

const comparisons = [
  { id: "workingTree", label: "Working tree" },
  { id: "againstMain", label: "Default branch" },
  { id: "previousCommit", label: "Previous commit" },
  { id: "againstCommit", label: "Select commit" },
] as const

const layerLabels: Record<ChangeLayer, string> = {
  staged: "Staged", unstaged: "Unstaged", conflict: "Conflicts", committed: "Committed",
}

export function ChangesPage({ gateway, repositories, checkout, worktree, onNavigationChange }: {
  gateway: WorkspaceChangesGateway; repositories: WorkspaceRepositoryIdentity[]; checkout?: WorkspaceRepositoryIdentity; worktree?: WorktreeSource
  onNavigationChange?: (navigation: ChangesNavigation | undefined) => void
}) {
  const [requestedRepositoryId, setRepositoryId] = useState<string>()
  const repository = checkout ?? repositories.find(item => item.id === requestedRepositoryId) ?? repositories[0]
  const repositoryId = repository?.id ?? ""
  const [comparison, setComparison] = useState<RepositoryComparison>("workingTree")
  // A worktree page opens on Default branch when its working tree is clean and Git can compare the two. After that the person decides.
  const [opening, setOpening] = useState(Boolean(worktree))
  const [head, setHead] = useState<WorktreeHead>()
  const [refresh, setRefresh] = useState(0)
  const [filter, setFilter] = useState<Filter>("all")
  const [commitSelection, setCommitSelection] = useState<{ repositoryId: string; commit: RepositoryCommit }>()
  const selectedCommit = commitSelection?.repositoryId === repositoryId ? commitSelection.commit : undefined
  const repositoryName = repository?.name ?? "Repository"
  useModelContext("page", { view: "Changes",
    items: repository ? [{ kind: "repository", title: repositoryName, ids: { repositoryId } }] : [],
  })
  const resetComparison = useCallback(() => { setComparison("workingTree"); setRefresh(value => value + 1) }, [])
  const choose = (next: RepositoryComparison) => { setOpening(false); setComparison(next) }
  const openingRead = useCallback((changes: RepositoryChangeList | undefined) => {
    const compare = changes?.comparison === "workingTree" && changes.headCommit !== null && changes.files.length === 0
    setOpening(compare)
    if (compare) setComparison("againstMain")
    else if (!changes) setComparison("workingTree")
  }, [])
  const headChanged = useCallback((changes: RepositoryChangeList | undefined, headError = false) => {
    if (changes || headError) setHead({ refresh, changes })
    onNavigationChange?.({ repositoryId, repositoryName, headCommit: changes?.headCommit, headError, onSelect: resetComparison })
  }, [onNavigationChange, refresh, repositoryId, repositoryName, resetComparison])
  useEffect(() => () => onNavigationChange?.(undefined), [onNavigationChange])
  const needsHead = Boolean(repositoryId && comparison === "againstCommit" && !selectedCommit)
  const headRead = useToolRead(needsHead ? ["repository_head", repositoryId, refresh] : null,
    signal => gateway.listRepositoryChanges(repositoryId, "workingTree", signal))
  useEffect(() => {
    if (needsHead) headChanged(headRead.data, Boolean(headRead.error))
  }, [needsHead, headRead.data, headRead.error, headChanged])

  return (
    <section className="mx-auto w-full max-w-[1600px] space-y-5 px-4 py-6 sm:px-8">
      <div className="flex flex-wrap items-end justify-between gap-4">
        <div>
          <h1 className="text-2xl font-semibold tracking-tight">Changes</h1>
          <p className="mt-1 text-sm text-muted-foreground">Inspect changes in your local checkout.</p>
        </div>
        {repository && <div className="flex flex-wrap items-center gap-2">
          {!checkout && <Select value={repositoryId} onValueChange={setRepositoryId}>
            <SelectTrigger aria-label="Repository" className="w-56 max-w-[65vw]"><SelectValue /></SelectTrigger>
            <SelectContent>
              {repositories.map(repository => <SelectItem key={repository.id} value={repository.id}>{repository.name}</SelectItem>)}
            </SelectContent>
          </Select>}
          <Button variant="outline" onClick={() => setRefresh(value => value + 1)}><RefreshCw /> Refresh</Button>
        </div>}
      </div>
      {worktree && repositoryId && <WorktreeSummary gateway={gateway} repositoryId={repositoryId} worktree={worktree} head={head} />}
      {!repositoryId ? <p role="status" className="rounded-lg border bg-card p-6 text-sm">This workspace has no registered repositories.</p> : <>
        <div role="group" aria-label="Comparison" className="flex flex-wrap gap-1 rounded-lg border bg-muted/50 p-1 w-fit">
          {comparisons.map(option => <Button key={option.id} size="sm" aria-pressed={comparison === option.id}
            variant={comparison === option.id ? "secondary" : "ghost"} onClick={() => choose(option.id)}>{option.label}</Button>)}
        </div>
        {comparison === "againstCommit" && <div className="space-y-2">
          <CommitCombobox key={repositoryId} gateway={gateway} repositoryId={repositoryId} value={selectedCommit}
            onSelect={commit => setCommitSelection({ repositoryId, commit })} />
          {selectedCommit?.subject && <p className="text-sm text-muted-foreground">{selectedCommit.subject}</p>}
        </div>}
        {comparison === "againstCommit" && !selectedCommit ? <p role="status" className="rounded-lg border bg-card p-6 text-sm">Choose a commit to compare with HEAD.</p>
          : <Comparison key={JSON.stringify([repositoryId, comparison, selectedCommit?.sha, refresh])} gateway={gateway} repositoryId={repositoryId}
            comparison={comparison} commit={comparison === "againstCommit" ? selectedCommit?.sha : undefined}
            filter={filter} onFilterChange={setFilter} onHeadChange={headChanged} showHead={!worktree}
            onOpeningRead={opening ? openingRead : undefined} />}
      </>}
    </section>
  )
}

function Comparison({ gateway, repositoryId, comparison, commit, filter, onFilterChange, onHeadChange, showHead, onOpeningRead }: {
  gateway: WorkspaceChangesGateway
  repositoryId: string
  comparison: RepositoryComparison
  commit?: string
  onHeadChange: (changes: RepositoryChangeList | undefined, headError?: boolean) => void
  filter: Filter
  onFilterChange: (filter: Filter) => void
  /** A worktree page names the branch and head commit in its summary instead. */
  showHead: boolean
  /** Receives each read that decides the first view, or nothing when Default branch fails, before the page paints it. */
  onOpeningRead?: (changes: RepositoryChangeList | undefined) => void
}) {
  const [selected, setSelected] = useState<ChangedFile>()
  const { data: changes, error } = useToolRead(["repository_changes_list", repositoryId, comparison, commit],
    signal => gateway.listRepositoryChanges(repositoryId, comparison, signal, commit))
  const fallback = useToolRead(error && comparison !== "workingTree" ? ["repository_head", repositoryId] : null,
    signal => gateway.listRepositoryChanges(repositoryId, "workingTree", signal))
  useEffect(() => {
    const failed = Boolean(fallback.error || (error && comparison === "workingTree"))
    onHeadChange(changes ?? fallback.data, failed)
  }, [changes, comparison, error, fallback.data, fallback.error, onHeadChange])
  useLayoutEffect(() => {
    if (changes || (error && comparison === "againstMain")) onOpeningRead?.(changes)
  }, [changes, comparison, error, onOpeningRead])

  if (error) return <p role="alert" className="rounded-lg border bg-card p-4 text-sm">{error.message}</p>
  if (!changes) return <p role="status" className="text-sm text-muted-foreground">Reading changes...</p>

  const groups: ChangeLayer[] = comparison !== "workingTree" ? ["committed"]
    : filter === "all" ? ["staged", "unstaged", "conflict"] : [filter]
  const visibleGroups = groups.map(layer => ({ layer, files: changes.files.filter(file => file.layer === layer) }))
    .filter(group => group.files.length > 0)
  const visibleSelection = selected && groups.includes(selected.layer) ? selected : undefined

  return (
    <div className="space-y-3">
      <div className="flex flex-wrap items-center gap-3 text-sm">
        {showHead && <><span className="inline-flex items-center gap-2 font-medium"><GitBranch aria-hidden="true" className="size-4" />
          {changes.branch ?? "Detached HEAD"}
        </span>
        <span className="font-mono text-xs text-muted-foreground" title={changes.headCommit ?? undefined}>
          {changes.headCommit?.slice(0, 8) ?? "No commits yet"}
        </span></>}
        {changes.baseRef && <Badge variant="outline" title={changes.baseCommit ?? undefined}>{comparison === "againstMain" ? "Merge base with" : "Compared with"} {comparison === "againstCommit" ? changes.baseCommit?.slice(0, 8) : changes.baseRef + " · " + changes.baseCommit?.slice(0, 8)}</Badge>}
        {comparison === "workingTree" && <div role="group" aria-label="Change filter" className="flex flex-wrap gap-1">
          {filters.map(option => <Button key={option.id} size="sm" aria-pressed={filter === option.id}
            variant={filter === option.id ? "secondary" : "ghost"} onClick={() => onFilterChange(option.id)}>
            {option.label} <span className="text-xs tabular-nums text-muted-foreground">
              {option.id === "all" ? changes.files.length : changes.files.filter(file => file.layer === option.id).length}
            </span>
          </Button>)}
        </div>}
      </div>
      {visibleGroups.length === 0 ? <p role="status" className="rounded-lg border bg-card p-6 text-sm">No changes in this view.</p>
        : <div className="grid min-w-0 gap-4 lg:grid-cols-[minmax(16rem,1fr)_minmax(0,3fr)]">
          <div aria-label="Changed files" className="max-h-[36vh] overflow-auto rounded-lg border bg-card p-2 lg:max-h-[65vh]">
            {visibleGroups.map(group => <div key={group.layer} className="pb-2 last:pb-0">
              <h2 className="px-2 py-1.5 text-xs font-semibold text-muted-foreground">{layerLabels[group.layer]} ({group.files.length})</h2>
              <ChangedFilesTree files={group.files} label={`${layerLabels[group.layer]} files`}
                selected={visibleSelection} onSelect={setSelected} />
            </div>)}
          </div>
          {visibleSelection ? <Patch key={JSON.stringify([visibleSelection.layer, visibleSelection.path])} gateway={gateway}
            repositoryId={repositoryId} file={visibleSelection} changes={changes} />
            : <p className="rounded-lg border bg-card p-6 text-sm text-muted-foreground">Select a file to see its diff.</p>}
        </div>}
    </div>
  )
}

const patchMessages: Record<Exclude<RepositoryPatch["state"], "text">, string> = {
  binary: "Binary file. There is no text diff to show.",
  conflict: "This file has unresolved conflicts. Resolve them in your checkout to see a regular patch.",
  tooLarge: "This patch exceeds the preview limit.",
  empty: "Git returned no patch. Refresh if the file changed.",
  directory: "This entry is an untracked directory.",
}

function Patch({ gateway, repositoryId, file, changes }: { gateway: WorkspaceChangesGateway; repositoryId: string; file: ChangedFile; changes: RepositoryChangeList }) {
  const { data, error } = useToolRead(["repository_changes_patch", repositoryId, file, changes.headCommit, changes.baseCommit, changes.comparison],
    signal => gateway.readRepositoryPatch(repositoryId, file, changes, signal))


  return (
    <div className="min-w-0 self-start overflow-hidden rounded-lg border bg-card">
      <div className="flex flex-wrap items-center justify-between gap-2 border-b bg-muted/50 px-4 py-3">
        <h2 className="min-w-0 break-all font-mono text-sm font-semibold">{file.path}</h2>
        <Badge variant="outline">{layerLabels[file.layer]}</Badge>
      </div>
      {error ? <p role="alert" className="p-4 text-sm">{error.message}</p>
        : !data ? <p role="status" className="p-4 text-sm text-muted-foreground">Reading patch...</p>
        : data.state === "text" ? <PatchLines text={data.text} />
        : <p role="status" className="p-4 text-sm text-muted-foreground">{patchMessages[data.state]}</p>}
    </div>
  )
}

function PatchLines({ text }: { text: string }) {
  const rows = patchRows(text)
  if (rows.length === 0) return <p role="status" className="p-4 text-sm text-muted-foreground">This change has no modified text lines.</p>
  return <pre aria-label="Unified diff" tabIndex={0} className="max-h-[65vh] overflow-auto py-2 text-xs leading-6">
    <code className="block min-w-max">{rows.map((row, index) => <span key={index}
      className={cn("grid grid-cols-[3rem_3rem_1.5rem_minmax(0,1fr)] pr-4",
        row.kind === "hunk" && "bg-sky-50 text-sky-900 dark:bg-sky-950/60 dark:text-sky-200",
        row.kind === "addition" && "bg-emerald-50 text-emerald-900 dark:bg-emerald-950/60 dark:text-emerald-200",
        row.kind === "deletion" && "bg-red-50 text-red-900 dark:bg-red-950/60 dark:text-red-200",
        row.kind === "annotation" && "text-muted-foreground",
      )}>
      <span aria-hidden="true" className="select-none pr-2 text-right text-muted-foreground">{row.oldLine}</span>
      <span aria-hidden="true" className="select-none pr-2 text-right text-muted-foreground">{row.newLine}</span>
      <span aria-hidden="true" className="select-none text-center">{row.kind === "addition" ? "+" : row.kind === "deletion" ? "-" : ""}</span>
      <span className="whitespace-pre">{row.text}{"\n"}</span>
    </span>)}</code>
  </pre>
}
