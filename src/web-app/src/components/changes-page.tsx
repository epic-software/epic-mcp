import { useEffect, useState } from "react"
import { GitBranch, RefreshCw } from "lucide-react"

import { Badge } from "@/components/ui/badge"
import { Button } from "@/components/ui/button"
import { Select, SelectContent, SelectItem, SelectTrigger, SelectValue } from "@/components/ui/select"
import type { ChangedFile, ChangeLayer, RepositoryChangeList, RepositoryComparison, RepositoryPatch, WorkspaceGateway, WorkspaceRepositoryIdentity } from "@/lib/workspace-gateway"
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
  { id: "againstMain", label: "Against main" },
] as const

const layerLabels: Record<ChangeLayer, string> = {
  staged: "Staged", unstaged: "Unstaged", conflict: "Conflicts", committed: "Committed",
}

const statusLabels: Record<string, string> = {
  A: "Added", D: "Deleted", M: "Modified", R: "Renamed", C: "Copied",
  T: "Type changed", U: "Conflict", "?": "Untracked",
}

function errorMessage(error: unknown, fallback: string) {
  return error instanceof Error ? error.message : fallback
}

export function ChangesPage({ gateway, repositories }: { gateway: WorkspaceGateway; repositories: WorkspaceRepositoryIdentity[] }) {
  const [repositoryId, setRepositoryId] = useState(repositories[0]?.id ?? "")
  const [comparison, setComparison] = useState<RepositoryComparison>("workingTree")
  const [refresh, setRefresh] = useState(0)
  const [filter, setFilter] = useState<Filter>("all")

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
        <Comparison key={JSON.stringify([repositoryId, comparison, refresh])} gateway={gateway} repositoryId={repositoryId} comparison={comparison} filter={filter} onFilterChange={setFilter} />
      </>}
    </section>
  )
}

function Comparison({ gateway, repositoryId, comparison, filter, onFilterChange }: {
  gateway: WorkspaceGateway
  repositoryId: string
  comparison: RepositoryComparison
  filter: Filter
  onFilterChange: (filter: Filter) => void
}) {
  const [result, setResult] = useState<Result<RepositoryChangeList>>()
  const [selected, setSelected] = useState<ChangedFile>()

  useEffect(() => {
    const controller = new AbortController()
    void gateway.listRepositoryChanges(repositoryId, comparison, controller.signal).then(
      data => { if (!controller.signal.aborted) setResult({ data }) },
      error => { if (!controller.signal.aborted) setResult({ error: errorMessage(error, "Could not list repository changes.") }) },
    )
    return () => controller.abort()
  }, [gateway, repositoryId, comparison])

  if (!result) return <p role="status" className="text-sm text-muted-foreground">Reading changes...</p>
  if ("error" in result) return <p role="alert" className="rounded-lg border bg-card p-4 text-sm">{result.error}</p>

  const changes = result.data
  const groups: ChangeLayer[] = comparison === "againstMain" ? ["committed"]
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
        {changes.baseRef && <Badge variant="outline" title={changes.baseCommit ?? undefined}>Merge base with {changes.baseRef} · {changes.baseCommit?.slice(0, 8)}</Badge>}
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
              <ul>{group.files.map(file => <li key={file.path}>
                <button type="button" aria-pressed={visibleSelection === file}
                  onClick={() => setSelected(file)}
                  className={cn("flex w-full items-start justify-between gap-2 rounded-md p-2 text-left hover:bg-muted focus-visible:outline-2 focus-visible:outline-ring",
                    visibleSelection === file && "bg-accent text-accent-foreground")}>
                  <span className="min-w-0 break-all font-mono text-xs">{file.path}
                    {file.oldPath && <span className="mt-1 block text-muted-foreground">From {file.oldPath}</span>}
                  </span>
                  <Badge variant="outline" className="shrink-0 text-[10px]">{statusLabels[file.status] ?? file.status}</Badge>
                </button>
              </li>)}</ul>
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

function Patch({ gateway, repositoryId, file, changes }: { gateway: WorkspaceGateway; repositoryId: string; file: ChangedFile; changes: RepositoryChangeList }) {
  const [result, setResult] = useState<Result<RepositoryPatch>>()
  const { headCommit, baseCommit } = changes

  useEffect(() => {
    const controller = new AbortController()
    void gateway.readRepositoryPatch(repositoryId, file, headCommit, baseCommit, controller.signal).then(
      data => { if (!controller.signal.aborted) setResult({ data }) },
      error => { if (!controller.signal.aborted) setResult({ error: errorMessage(error, "Could not load the patch.") }) },
    )
    return () => controller.abort()
  }, [gateway, repositoryId, file, headCommit, baseCommit])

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
  let inHunk = false
  return <pre aria-label="Unified diff" tabIndex={0} className="max-h-[65vh] overflow-auto py-2 text-xs leading-6">
    <code className="block min-w-max">{text.replace(/\r?\n$/, "").split(/\r?\n/).map((line, index) => {
      if (line.startsWith("diff --git ")) inHunk = false
      const hunk = line.startsWith("@@")
      if (hunk) inHunk = true
      return <span key={index} className={cn("block px-4",
        hunk && "bg-sky-50 text-sky-900 dark:bg-sky-950/60 dark:text-sky-200",
        inHunk && line.startsWith("+") && "bg-emerald-50 text-emerald-900 dark:bg-emerald-950/60 dark:text-emerald-200",
        inHunk && line.startsWith("-") && "bg-red-50 text-red-900 dark:bg-red-950/60 dark:text-red-200",
      )}>{line}{"\n"}</span>
    })}</code>
  </pre>
}
