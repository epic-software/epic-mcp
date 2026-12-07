import { DraftMarker } from "@epic/web-ui/chrome/leave-guard"
import { useDraft, type Scope } from "@epic/web-ui/scope"
import { useToolRead } from "@epic/web-ui/tool-read"
import { href } from "@epic/web-ui/router"
import { ToolError } from "@epic/web-ui/tools"
import { changesRoute } from "./routes"
import { useEffect, useLayoutEffect, useRef, useState, type FormEvent } from "react"
import { ArrowRight, ArrowUp, Folder, FolderPlus, X } from "lucide-react"

import { Button } from "@epic/web-ui/components/button"
import { Card, CardContent } from "@epic/web-ui/components/card"
import { Dialog, DialogContent, DialogDescription, DialogFooter, DialogHeader, DialogTitle, DialogTrigger } from "@epic/web-ui/components/dialog"
import { Input } from "@epic/web-ui/components/input"
import { Label } from "@epic/web-ui/components/label"
import { workspaceSetupDraft, type WorkspaceEntry, type WorkspaceIdentity } from "@epic/web-ui/contracts"
import type { WorkspaceRepositoryDraft, WorkspaceSetupGateway } from "./workspace-tools"

function WorkspaceFlask() {
  return (
    <svg aria-hidden="true" viewBox="0 0 24 30" className="h-19 w-15 shrink-0" shapeRendering="crispEdges">
      <path fill="#1c1b36" d="M7 9h10v4h-2v4h2v3h2v3h2v5h-2v1H5v-1H3v-5h2v-3h2v-3h2v-4H7z" />
      <path fill="#a5a8e9" d="M8 10h8v2h-3v6h3v3h2v3h2v3h-2v1H6v-1H4v-3h2v-3h2v-3h3v-6H8z" />
      <path fill="#edf0ff" d="M9 10h6v1h-3v7h3v2h-4v1H8v-2h2v-8H9z" />
      <path fill="#55c6f2" d="M9 21h7v2h2v2h1v2H5v-2h2v-2h2z" />
      <path fill="#25284a" d="M7 23h3v4H7zm4-2h3v6h-3zm4-1h3v7h-3z" />
      <path fill="#b6f0ff" d="M8 24h1v2H8z" />
      <path fill="#9ef6b9" d="M12 22h1v4h-1zM11 7h2v2h-2z" />
      <path fill="#f9da79" d="M16 21h1v5h-1zM16 5h2v2h-2z" />
      <path fill="#73d4ff" d="M11 2h3v3h-3zM7 6h2v2H7z" />
      <path fill="#c3ecff" d="M12 2h1v1h-1zM8 22h1v1H8z" />
    </svg>
  )
}

function RepositoryFolderPicker({ gateway, onSelect }: { gateway: WorkspaceSetupGateway; onSelect: (path: string) => void }) {
  const [request, setRequest] = useState<{ path?: string }>({})
  const [address, setAddress] = useState("")
  const [lastListing, setLastListing] = useState<Awaited<ReturnType<WorkspaceSetupGateway["browseFolders"]>>>()
  const { data, error, status, reload } = useToolRead(["workspace_browse_folders", request.path],
    signal => gateway.browseFolders(request.path, signal))
  const loading = status === "idle" || status === "loading"
  const listing = data ?? lastListing
  useEffect(() => {
    if (!data) return
    setLastListing(data)
    setAddress(data.path)
  }, [data])

  function navigate(path: string) {
    if (path === request.path) reload()
    else setRequest({ path })
  }
  const parent = listing?.parent

  return (
    <DialogContent className="min-w-0 bg-card">
      <DialogHeader>
        <DialogTitle>Select repository folder</DialogTitle>
        <DialogDescription>Browse folders on the computer running Epic.</DialogDescription>
      </DialogHeader>
      <form className="flex min-w-0 gap-2" onSubmit={(event) => { event.preventDefault(); if (!loading && address.trim()) navigate(address) }}>
        <Input aria-label="Folder path" value={address} onChange={(event) => setAddress(event.target.value)} disabled={loading} />
        <Button type="submit" variant="outline" disabled={loading || !address.trim()}>Go</Button>
      </form>
      <div className="min-w-0 space-y-2">
        {parent && <Button type="button" variant="ghost" size="sm" disabled={loading} onClick={() => navigate(parent)}><ArrowUp aria-hidden="true" /> Parent folder</Button>}
        {loading ? <p role="status" className="px-2 text-sm text-muted-foreground">Loading folders…</p>
          : listing?.folders.length ? <ul aria-label="Folders" className="max-h-[40dvh] overflow-auto rounded-md border border-border p-1">
            {listing.folders.map((folder) => <li key={folder.path}>
              <Button type="button" variant="ghost" className="w-full justify-start text-left" onClick={() => navigate(folder.path)}>
                <Folder aria-hidden="true" className="text-primary" /><span className="truncate">{folder.name}</span>
              </Button>
            </li>)}
          </ul>
            : listing && <p className="px-2 text-sm text-muted-foreground">This folder has no subfolders.</p>}
        {error && <p role="alert" className="text-sm text-destructive">{error.message}</p>}
      </div>
      <DialogFooter>
        <Button type="button" disabled={loading || !parent} onClick={() => { if (listing) onSelect(listing.path) }}
          className="bg-action text-action-foreground hover:bg-action/90">Use this folder</Button>
      </DialogFooter>
    </DialogContent>
  )
}

type LaunchAttempt = { draftId: string; name: string; repositories: WorkspaceRepositoryDraft[] }
type SetupDraft = { name: string; repositories: WorkspaceRepositoryDraft[]; pendingLaunch?: LaunchAttempt }

const blank: SetupDraft = { name: "", repositories: [] }

export function WorkspaceSetup({ entry, scope, gateway, holdSelection, onOpenWorkspace, onWorkspaceRegistered, onOpenWithoutLinking }: {
  entry: Extract<WorkspaceEntry, { mode: "setup" }>
  /** The launch scope. Setup belongs to no workspace, so a workspace is not what ends its draft. */
  scope: Scope
  gateway: WorkspaceSetupGateway
  holdSelection: <T>(work: Promise<T>) => Promise<T>
  onOpenWorkspace: (workspace: WorkspaceIdentity) => Promise<void>
  onWorkspaceRegistered: (workspace: WorkspaceIdentity) => void
  onOpenWithoutLinking: (workspace?: WorkspaceIdentity) => void
}) {
  const visible = useRef(false)
  useLayoutEffect(() => {
    visible.current = true
    return () => { visible.current = false }
  }, [])
  // The scope holds what is typed, so the shell reads it without a render, and it outlives this form. Blank input is no draft.
  const [{ name, repositories, pendingLaunch }, setDraft, draft] = useDraft(scope, workspaceSetupDraft(entry.draftId), {
    label: "Workspace setup", initial: blank, dirty: value => Boolean(value.name.trim() || value.repositories.length),
  })
  const setName = (name: string) => setDraft(current => ({ ...current, name }))
  const setRepositories = (change: (current: WorkspaceRepositoryDraft[]) => WorkspaceRepositoryDraft[]) =>
    setDraft(current => ({ ...current, repositories: change(current.repositories) }))
  const setPendingLaunch = (pendingLaunch: LaunchAttempt | undefined) => setDraft(current => ({ ...current, pendingLaunch }))
  const [pickerOpen, setPickerOpen] = useState(false)
  const [launching, setLaunching] = useState(false)
  const launchInFlight = useRef(false)
  const [savedWorkspace, setSavedWorkspace] = useState<WorkspaceIdentity>()
  const [error, setError] = useState("")

  function addRepository(path: string) {
    setPickerOpen(false)
    setError("")
    if (repositories.some((repository) => repository.path === path)) {
      setError("That repository folder is already selected.")
      return
    }
    setRepositories(current => [...current, { path, name: path.split(/[\\/]/).filter(Boolean).at(-1) ?? "", shortKey: "" }])
  }

  const hasDraft = draft.dirty()
  const complete = Boolean(name.trim()) && repositories.every(repository => repository.name.trim() && repository.shortKey.trim())
  const formLocked = launching || pendingLaunch !== undefined

  function updateRepository(path: string, change: Partial<Pick<WorkspaceRepositoryDraft, "name" | "shortKey">>) {
    setRepositories(current => current.map(repository => repository.path === path ? { ...repository, ...change } : repository))
  }

  async function launch(event: FormEvent<HTMLFormElement>) {
    event.preventDefault()
    if (launchInFlight.current || savedWorkspace || (!pendingLaunch && !complete)) return
    const attempt = pendingLaunch ?? {
      draftId: entry.draftId, name: name.trim(), repositories: repositories.map(repository => ({
        ...repository, name: repository.name.trim(), shortKey: repository.shortKey.trim(),
      })),
    }
    launchInFlight.current = true
    setPendingLaunch(attempt)
    setLaunching(true)
    setError("")
    let registrationConfirmed = false
    try {
      const workspace = await holdSelection(gateway.launchWorkspace(attempt.draftId, attempt.name, attempt.repositories))
      registrationConfirmed = true
      draft.clear()
      setSavedWorkspace(workspace)
      onWorkspaceRegistered(workspace)
      if (visible.current) await onOpenWorkspace(workspace)
    } catch (failure) {
      if (!registrationConfirmed) {
        const outcome = failure instanceof ToolError ? failure.writeOutcome : undefined
        // A refusal of a retry only describes that request. The earlier registration may still exist.
        const canEdit = outcome === "NotCommitted" || (outcome === "Rejected" && !pendingLaunch)
        setPendingLaunch(canEdit ? undefined : attempt)
      }
      setError(failure instanceof Error ? failure.message : "Epic could not launch the workspace.")
    } finally {
      launchInFlight.current = false
      setLaunching(false)
    }
  }

  return (
    <div className="workspace-setup relative flex flex-col items-center px-5 pt-[clamp(3.5rem,8vh,6.5rem)] pb-8 text-foreground">
      <DraftMarker label="Workspace setup" dirty={hasDraft} />
      <header className="w-full text-center">
        <p aria-label="Epic Prompt Builder" className="font-brand leading-none font-normal text-foreground [font-synthesis:none] [text-shadow:0_5px_var(--border)]">
          <span aria-hidden="true" className="block text-6xl sm:text-[5.5rem]">EPIC</span>
          <span aria-hidden="true" className="mt-5 block text-[clamp(2rem,7vw,4rem)] leading-[1.24]">PROMPT<br />BUILDER</span>
        </p>
        <div aria-hidden="true" className="mt-5 font-brand text-sm tracking-[0.2em] text-primary">··· + ···</div>
        <h1 className="mt-4 text-xl font-light text-muted-foreground sm:text-2xl">{entry.firstWorkspace ? "Create your first workspace" : "Create a workspace"}</h1>
      </header>
      {savedWorkspace ? <div className="mt-8 space-y-4 text-center">
        <p role="status">{savedWorkspace.name} is ready.</p>
        <div className="flex flex-wrap justify-center gap-2">
          <Button type="button" disabled={launching} onClick={async () => {
            setLaunching(true)
            try { await onOpenWorkspace(savedWorkspace) } finally { setLaunching(false) }
          }}>Retry linking workspace</Button>
          <Button type="button" variant="outline" disabled={launching}
            onClick={() => onOpenWithoutLinking(savedWorkspace)}>Open without linking</Button>
        </div>
      </div> : <Dialog open={pickerOpen} onOpenChange={setPickerOpen}>
        <form className="mt-[clamp(1.75rem,5vh,3.5rem)] flex w-full max-w-[30.6rem] flex-col items-center gap-[clamp(1.5rem,4vh,3rem)]" onSubmit={launch}>
          <Card className="w-full gap-0 rounded-2xl border-border bg-card py-0 text-foreground shadow-[0_16px_48px_#00000040]">
            <CardContent className="px-4 sm:px-7">
              <div className="flex items-center gap-3 py-6 sm:gap-5">
                <WorkspaceFlask />
                <div className="min-w-0 flex-1 space-y-2">
                  <Label htmlFor="workspace-name" className="text-sm font-medium text-foreground">Workspace name</Label>
                  <Input id="workspace-name" type="text" placeholder="Epic Development" required maxLength={200}
                    className="h-12 rounded-lg border-input bg-background text-base text-foreground placeholder:text-muted-foreground md:text-base"
                    value={name} onChange={(event) => setName(event.target.value)} disabled={formLocked} />
                </div>
              </div>
              <ul aria-label="Repositories" className="border-t border-border">
                {repositories.map((repository, index) => (
                  <li key={repository.path} className="space-y-4 border-b border-border py-5">
                    <div className="flex min-w-0 items-center gap-2 text-xs text-muted-foreground">
                      <Folder aria-hidden="true" className="size-4 shrink-0" />
                      <span title={repository.path} className="min-w-0 flex-1 truncate">{repository.path}</span>
                      <Button type="button" variant="ghost" size="icon-sm" aria-label={`Remove ${repository.path}`} disabled={formLocked}
                        className="hover:bg-accent hover:text-foreground" onClick={() => { setRepositories(current => current.filter(item => item.path !== repository.path)); setError("") }}>
                        <X aria-hidden="true" />
                      </Button>
                    </div>
                    <div className="grid gap-4 sm:grid-cols-[minmax(0,1fr)_9rem]">
                      <div className="space-y-2">
                        <Label htmlFor={`repository-name-${index}`} className="text-sm font-medium text-foreground">Repository name</Label>
                        <Input id={`repository-name-${index}`} required maxLength={100} value={repository.name} disabled={formLocked}
                          placeholder="Repository name" onChange={event => updateRepository(repository.path, { name: event.target.value })}
                          className="h-11 rounded-lg border-input bg-background text-foreground placeholder:text-muted-foreground" />
                      </div>
                      <div className="space-y-2">
                        <Label htmlFor={`repository-key-${index}`} className="text-sm font-medium text-foreground">Short key</Label>
                        <Input id={`repository-key-${index}`} required value={repository.shortKey} disabled={formLocked}
                          placeholder="e.g. API" onChange={event => updateRepository(repository.path, { shortKey: event.target.value })}
                          className="h-11 rounded-lg border-input bg-background font-mono text-foreground placeholder:font-sans placeholder:text-muted-foreground" />
                      </div>
                    </div>
                  </li>
                ))}
                <li className="py-2">
                  <DialogTrigger asChild>
                    <Button type="button" variant="ghost" className="h-12 w-full justify-start rounded-lg px-2 text-sm font-medium text-muted-foreground hover:bg-accent hover:text-foreground" disabled={formLocked}>
                      <FolderPlus aria-hidden="true" />
                      Add repository
                      <ArrowRight aria-hidden="true" className="ml-auto" />
                    </Button>
                  </DialogTrigger>
                </li>
              </ul>
              {error && <p role="alert" className="border-t border-border py-3 text-sm text-destructive">{error}</p>}
            </CardContent>
          </Card>
          <Button type="submit" size="lg" className="h-12 gap-3 rounded-xl bg-action text-base font-medium text-action-foreground shadow-lg shadow-action/15 hover:bg-action/90 has-[>svg]:px-7 focus-visible:ring-ring focus-visible:ring-offset-2 focus-visible:ring-offset-background disabled:bg-action/45 disabled:text-action-foreground/70 disabled:opacity-100"
            disabled={launching || (!pendingLaunch && !complete)}>
            {launching ? "Launching workspace…" : pendingLaunch ? "Check workspace registration" : "Launch workspace"}
            <ArrowRight aria-hidden="true" />
          </Button>
        </form>
        {pickerOpen && <RepositoryFolderPicker gateway={gateway} onSelect={addRepository} />}
      </Dialog>}
      <footer className="workspace-empty-epicness-glow mt-auto w-full pt-10 text-center font-mono text-xs tracking-[0.18em] text-muted-foreground">
        <a href={href(changesRoute, {})} className="inline-block rounded-sm px-2 py-1 underline-offset-4 hover:underline focus-visible:outline-none focus-visible:ring-2 focus-visible:ring-ring"
          onClick={event => {
            event.preventDefault()
            if (entry.workspace) void onOpenWorkspace(entry.workspace)
            else onOpenWithoutLinking(undefined)
          }}>
          PROCEED TO EMPTY EPICNESS →
        </a>
      </footer>
    </div>
  )
}
