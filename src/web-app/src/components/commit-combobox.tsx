import { useEffect, useId, useRef, useState } from "react"
import { ChevronsUpDown } from "lucide-react"

import { Button } from "@/components/ui/button"
import { Input } from "@/components/ui/input"
import { nextCommitIndex } from "@/lib/repository-changes"
import type { RepositoryCommit, ChangesGateway } from "@/lib/workspace-gateway"
import { cn } from "@/lib/utils"

export function CommitCombobox({ gateway, repositoryId, value, onSelect }: {
  gateway: Pick<ChangesGateway, "listRepositoryCommits">
  repositoryId: string
  value?: RepositoryCommit
  onSelect: (commit: RepositoryCommit) => void
}) {
  const id = useId()
  const input = useRef<HTMLInputElement>(null)
  const [open, setOpen] = useState(false)
  const [query, setQuery] = useState(value?.shortSha ?? "")
  const [result, setResult] = useState<{ query: string; commits: RepositoryCommit[]; error?: string }>()
  const [active, setActive] = useState(-1)
  const [validation, setValidation] = useState("")
  const commits = result?.query === query ? result.commits : []
  const loading = open && result?.query !== query

  useEffect(() => {
    if (!open) return
    const controller = new AbortController()
    const timer = setTimeout(() => {
      gateway.listRepositoryCommits(repositoryId, query.trim(), controller.signal).then(
        commits => { if (!controller.signal.aborted) setResult({ query, commits }) },
        error => { if (!controller.signal.aborted) setResult({ query, commits: [], error: error instanceof Error ? error.message : "Could not search commits." }) },
      )
    }, query.trim() ? 250 : 0)
    return () => { clearTimeout(timer); controller.abort() }
  }, [gateway, repositoryId, query, open])

  useEffect(() => {
    if (open && active >= 0) document.getElementById(id + "-" + active)?.scrollIntoView({ block: "nearest" })
  }, [open, active, id])

  function choose(commit: RepositoryCommit) {
    setQuery(commit.shortSha)
    setOpen(false)
    setActive(-1)
    setValidation("")
    onSelect(commit)
  }

  return <div className="relative w-full sm:w-96" onBlur={event => {
    if (!event.currentTarget.contains(event.relatedTarget)) setOpen(false)
  }}>
    <div className="relative">
      <Input ref={input} role="combobox" aria-label="Compare with commit" aria-autocomplete="list"
        aria-expanded={open} aria-controls={id} aria-activedescendant={open && active >= 0 && commits[active] ? id + "-" + active : undefined}
        aria-describedby={validation ? id + "-error" : undefined} aria-invalid={Boolean(validation)}
        value={query} autoComplete="off" placeholder="Search commits or paste a SHA" className="pr-10"
        onFocus={() => setOpen(true)}
        onChange={event => { setQuery(event.target.value); setActive(-1); setValidation(""); setOpen(true) }}
        onKeyDown={event => {
          if (event.key === "Escape") { setOpen(false); return }
          if (["ArrowDown", "ArrowUp", "Home", "End"].includes(event.key) && (open || event.key.startsWith("Arrow"))) {
            event.preventDefault()
            setOpen(true)
            setActive(nextCommitIndex(active, event.key, commits.length))
          } else if (event.key === "Enter") {
            event.preventDefault()
            if (active >= 0 && commits[active]) choose(commits[active])
            else if (/^[a-f0-9]{4,64}$/i.test(query.trim())) {
              choose({ sha: query.trim(), shortSha: query.trim(), subject: "", author: "", committedAt: "" })
            } else if (commits[0]) choose(commits[0])
            else setValidation("Choose a commit suggestion or enter a commit SHA.")
          }
        }} />
      <Button type="button" variant="ghost" size="icon-sm" aria-label="Show commits"
        className="absolute top-1 right-1" onMouseDown={event => event.preventDefault()}
        onClick={() => { input.current?.focus(); setOpen(!open) }}><ChevronsUpDown aria-hidden="true" /></Button>
    </div>
    {validation && <p id={id + "-error"} role="alert" className="mt-1 text-sm text-destructive">{validation}</p>}
    {open && <div className="absolute top-full z-40 mt-1 w-full rounded-md border bg-popover text-popover-foreground shadow-md">
      <ul id={id} role="listbox" aria-label="Commits" aria-busy={loading} className="max-h-72 overflow-auto p-1">
        {commits.map((commit, index) => <li id={id + "-" + index} key={commit.sha} role="option"
          aria-selected={index === active} onMouseDown={event => event.preventDefault()} onMouseEnter={() => setActive(index)} onClick={() => choose(commit)}
          className={cn("cursor-pointer rounded-sm px-3 py-2 text-sm", index === active && "bg-accent text-accent-foreground")}>
          <span className="block truncate font-medium">{commit.subject || commit.shortSha}</span>
          <span className="mt-0.5 block truncate text-xs text-muted-foreground"><span className="font-mono">{commit.shortSha}</span> · {commit.author}</span>
        </li>)}
      </ul>
      {(loading || commits.length === 0) && <p role="status" className="px-4 pb-3 text-sm text-muted-foreground">
        {loading ? "Searching commits..." : result?.error ?? "No matching commits. You can enter a commit SHA."}
      </p>}
    </div>}
  </div>
}
