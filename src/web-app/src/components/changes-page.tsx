import { useCallback, useEffect, useState } from "react"
import { GitBranch, RefreshCw } from "lucide-react"

import { CommitCombobox } from "@/components/commit-combobox"
import { ChangedFilesTree } from "@/components/changed-files-tree"
import { patchRows, type ChangesNavigation } from "@/lib/repository-changes"
import { Badge } from "@/components/ui/badge"
import { Button } from "@/components/ui/button"
import { Select, SelectContent, SelectItem, SelectTrigger, SelectValue } from "@/components/ui/select"
import type { ChangedFile, ChangeLayer, RepositoryChangeList, RepositoryCommit, RepositoryComparison, RepositoryPatch, ChangesGateway, WorkspaceRepositoryIdentity } from "@/lib/workspace-gateway"
import { cn } from "@/lib/utils"

type Filter = "all" | "staged" | "unstaged"
type Result<T> = { data: T } | { error: string }

const filters = [
  { id: "all", label: "All" },
  { id: "staged", label: "Staged" },
  { id: "unstaged", label: "Unstaged" },
] as const

const comparisons = [
  { id: "workingTree", label: "Working tree" },
  { id: "againstMain", label: "Main / master" },
  { id: "previousCommit", label: "Previous commit" },
  { id: "againstCommit", label: "Select commit" },
] as const

const layerLabels: Record<ChangeLayer, string> = {
  staged: "Staged", unstaged: "Unstaged", conflict: "Conflicts", committed: "Committed",
}

function errorMessage(error: unknown, fallback: string) {
  return error instanceof Error ? error.message : fallback
}

export function ChangesPage({ gateway, repositories, onNavigationChange }: { gateway: ChangesGateway; repositories: WorkspaceRepositoryIdentity[]; onNavigationChange?: (navigation: ChangesNavigation | undefined) => void }) {
  const [repositoryId, setRepositoryId] = useState(repositories[0]?.id ?? "")
  const [comparison, setComparison] = useState<RepositoryComparison>("workingTree")
  const [refresh, setRefresh] = useState(0)
  const [filter, setFilter] = useState<Filter>("all")
  const [commitSelection, setCommitSelection] = useState<{ repositoryId: string; commit: RepositoryCommit }>()
  const selectedCommit = commitSelection?.repositoryId === repositoryId ? commitSelection.commit : undefined
  const repositoryName = repositories.find(repository => repository.id === repositoryId)?.name ?? "Repository"
  const resetComparison = useCallback(() => { setComparison("workingTree"); setRefresh(value => value + 1) }, [])
  const headChanged = useCallback((headCommit: string | null | undefined, headError = false) => {
    onNavigationChange?.({ repositoryId, repositoryName, headCommit, headError, onSelect: resetComparison })
  }, [onNavigationChange, repositoryId, repositoryName, resetComparison])
  useEffect(() => () => onNavigationChange?.(undefined), [onNavigationChange])
  // biome-ignore lint/correctness/useExhaustiveDependencies(refresh): Refresh re-reads HEAD for the same repository and comparison.
  useEffect(() => {
    if (!repositoryId || comparison !== "againstCommit" || selectedCommit) return
    const controller = new AbortController()
    headChanged(undefined)
    gateway.listRepositoryChanges(repositoryId, "workingTree", controller.signal).then(
      data => { if (!controller.signal.aborted) headChanged(data.headCommit) },
      () => { if (!controller.signal.aborted) headChanged(undefined, true) },
    )
    return () => controller.abort()
  }, [gateway, repositoryId, comparison, selectedCommit, refresh, headChanged])

  return (
    <section className="mx-auto w-full max-w-[1600px] space-y-5 px-4 py-6 sm:px-8">
      <div className="flex flex-wrap items-end justify-between gap-4">
        <div>
          <h1 className="text-2xl font-semibold tracking-tight">Changes</h1>
          <p className="mt-1 text-sm text-muted-foreground">Inspect changes in your local checkout.</p>
        </div>
        {repositories.length > 0 && <div className="flex flex-wrap items-center gap-2">
          <Select value={repositoryId} onValueChange={setRepositoryId}>
            <SelectTrigger aria-label="Repository" className="w-56 max-w-[65vw]"><SelectValue /></SelectTrigger>
            <SelectContent>
              {repositories.map(repository => <SelectItem key={repository.id} value={repository.id}>{repository.name}</SelectItem>)}
            </SelectContent>
          </Select>
          <Button variant="outline" onClick={() => setRefresh(value => value + 1)}><RefreshCw /> Refresh</Button>
        </div>}
      </div>
      {!repositoryId ? <p role="status" className="rounded-lg border bg-card p-6 text-sm">This workspace has no registered repositories.</p> : <>
        <div role="group" aria-label="Comparison" className="flex flex-wrap gap-1 rounded-lg border bg-muted/50 p-1 w-fit">
          {comparisons.map(option => <Button key={option.id} size="sm" aria-pressed={comparison === option.id}
            variant={comparison === option.id ? "secondary" : "ghost"} onClick={() => setComparison(option.id)}>{option.label}</Button>)}
        </div>
        {comparison === "againstCommit" && <div className="space-y-2">
          <CommitCombobox key={repositoryId} gateway={gateway} repositoryId={repositoryId} value={selectedCommit}
            onSelect={commit => setCommitSelection({ repositoryId, commit })} />
          {selectedCommit?.subject && <p className="text-sm text-muted-foreground">{selectedCommit.subject}</p>}
        </div>}
        {comparison === "againstCommit" && !selectedCommit ? <p role="status" className="rounded-lg border bg-card p-6 text-sm">Choose a commit to compare with HEAD.</p>
          : <Comparison key={JSON.stringify([repositoryId, comparison, selectedCommit?.sha, refresh])} gateway={gateway} repositoryId={repositoryId}
            comparison={comparison} commit={comparison === "againstCommit" ? selectedCommit?.sha : undefined}
            filter={filter} onFilterChange={setFilter} onHeadChange={headChanged} />}
      </>}
    </section>
  )
}

function Comparison({ gateway, repositoryId, comparison, commit, filter, onFilterChange, onHeadChange }: {
  gateway: ChangesGateway
  repositoryId: string
  comparison: RepositoryComparison
  commit?: string
  onHeadChange: (headCommit: string | null | undefined, headError?: boolean) => void
  filter: Filter
  onFilterChange: (filter: Filter) => void
}) {
  const [result, setResult] = useState<Result<RepositoryChangeList>>()
  const [selected, setSelected] = useState<ChangedFile>()

  useEffect(() => {
    const controller = new AbortController()
    onHeadChange(undefined)
    void gateway.listRepositoryChanges(repositoryId, comparison, controller.signal, commit).then(
      data => { if (!controller.signal.aborted) { setResult({ data }); onHeadChange(data.headCommit) } },
      error => {
        if (controller.signal.aborted) return
        setResult({ error: errorMessage(error, "Could not list repository changes.") })
        if (comparison === "workingTree") { onHeadChange(undefined, true); return }
        gateway.listRepositoryChanges(repositoryId, "workingTree", controller.signal).then(
          data => { if (!controller.signal.aborted) onHeadChange(data.headCommit) },
          () => { if (!controller.signal.aborted) onHeadChange(undefined, true) },
        )
      },
    )
    return () => controller.abort()
  }, [gateway, repositoryId, comparison, commit, onHeadChange])

  if (!result) return <p role="status" className="text-sm text-muted-foreground">Reading changes...</p>
  if ("error" in result) return <p role="alert" className="rounded-lg border bg-card p-4 text-sm">{result.error}</p>

  const changes = result.data
  const groups: ChangeLayer[] = comparison !== "workingTree" ? ["committed"]
    : filter === "all" ? ["staged", "unstaged", "conflict"] : [filter]
  const visibleGroups = groups.map(layer => ({ layer, files: changes.files.filter(file => file.layer === layer) }))
    .filter(group => group.files.length > 0)
  const visibleSelection = selected && groups.includes(selected.layer) ? selected : undefined

  return (
    <div className="space-y-3">
      <div className="flex flex-wrap items-center gap-3 text-sm">
        <span className="inline-flex items-center gap-2 font-medium"><GitBranch aria-hidden="true" className="size-4" />
          {changes.branch ?? "Detached HEAD"}
        </span>
        <span className="font-mono text-xs text-muted-foreground" title={changes.headCommit ?? undefined}>
          {changes.headCommit?.slice(0, 8) ?? "No commits yet"}
        </span>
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

function Patch({ gateway, repositoryId, file, changes }: { gateway: Pick<ChangesGateway, "readRepositoryPatch">; repositoryId: string; file: ChangedFile; changes: RepositoryChangeList }) {
  const [result, setResult] = useState<Result<RepositoryPatch>>()

  useEffect(() => {
    const controller = new AbortController()
    void gateway.readRepositoryPatch(repositoryId, file, changes, controller.signal).then(
      data => { if (!controller.signal.aborted) setResult({ data }) },
      error => { if (!controller.signal.aborted) setResult({ error: errorMessage(error, "Could not load the patch.") }) },
    )
    return () => controller.abort()
  }, [gateway, repositoryId, file, changes])

  return (
    <div className="min-w-0 self-start overflow-hidden rounded-lg border bg-card">
      <div className="flex flex-wrap items-center justify-between gap-2 border-b bg-muted/50 px-4 py-3">
        <h2 className="min-w-0 break-all font-mono text-sm font-semibold">{file.path}</h2>
        <Badge variant="outline">{layerLabels[file.layer]}</Badge>
      </div>
      {!result ? <p role="status" className="p-4 text-sm text-muted-foreground">Reading patch...</p>
        : "error" in result ? <p role="alert" className="p-4 text-sm">{result.error}</p>
        : result.data.state === "text" ? <PatchLines text={result.data.text} />
        : <p role="status" className="p-4 text-sm text-muted-foreground">{patchMessages[result.data.state]}</p>}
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
