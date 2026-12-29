import { useId, useState, type FormEvent } from "react"
import { FolderGit2 } from "lucide-react"
import { useToolRead } from "@epic/web-features/tool-read"
import { errorMessage } from "@epic/web-features/errors"
import { Button } from "@epic/web-ui/components/button"
import { Input } from "@epic/web-ui/components/input"
import { Label } from "@epic/web-ui/components/label"
import { Card } from "@epic/web-ui/components/card"
import { Dialog, DialogClose, DialogContent, DialogDescription, DialogFooter, DialogHeader, DialogTitle, DialogTrigger } from "@epic/web-ui/components/dialog"
import type { CheckoutOperation, RepositoryCandidates, RepositoryLinkRequest } from "./workspace-contracts"
import type { createWorkspaceTools } from "./workspace-tools"

type Gateway = ReturnType<typeof createWorkspaceTools>
type Candidate = RepositoryCandidates["repositories"][number]

export function RepositoryLinking({ gateway, operations, repositoryIds, revision, canLink, onStart }: {
  gateway: Gateway
  operations: readonly CheckoutOperation[]
  repositoryIds: readonly string[]
  revision: number
  canLink: boolean
  onStart: (operation: CheckoutOperation) => void
}) {
  const candidates = useToolRead(["workspace_repository_candidates_list", ...repositoryIds],
    signal => gateway.listCandidates(signal), { revision })
  const repositories = candidates.data?.repositories ?? []
  return <section aria-label="Not yet linked" className="space-y-3">
    <div className="flex flex-wrap items-center justify-between gap-3">
      <h2 className="text-lg font-semibold">Not yet linked</h2>
      {canLink && <LinkDialog gateway={gateway} onStart={onStart} />}
    </div>
    {candidates.error && <p role="alert" className="text-sm">{candidates.error.message}</p>}
    {!candidates.data && !candidates.error && <p role="status" className="text-sm">Reading provider repositories...</p>}
    {candidates.data?.errors.map(failure => <p role="alert" className="text-sm" key={failure.connectionId}>{failure.message}</p>)}
    {repositories.length > 0 && <Card className="gap-0 rounded-xl py-0 shadow-none">
      <ul aria-label="Remote repositories" className="divide-y">
        {repositories.map(candidate => {
          const operation = operations.find(item => item.sourceKey === candidate.sourceKey)
          return <li key={JSON.stringify([candidate.connectionId, candidate.locator])}
            className="grid grid-cols-[auto_minmax(0,1fr)_auto] items-center gap-3 px-4 py-3">
            <FolderGit2 className="mt-0.5 size-4 self-start text-primary" aria-hidden />
            <div className="min-w-0 space-y-0.5 wrap-anywhere">
              <h3 className="text-base leading-snug font-semibold">{candidate.name}</h3>
              <p className="text-sm text-muted-foreground">{candidate.provider} / {candidate.owner}</p>
            </div>
            {operation?.state === "linking" ? <span role="status" className="text-sm text-muted-foreground">Linking...</span>
              : canLink && <LinkDialog candidate={candidate} retry={operation?.state === "failed" ? operation.checkoutName : undefined} gateway={gateway} onStart={onStart} />}
          </li>
        })}
      </ul>
    </Card>}
    {candidates.data && repositories.length === 0 && <p className="text-sm text-muted-foreground">No unlinked provider repositories.</p>}
    {operations.map(operation => <p key={operation.checkoutName}
      role={operation.state === "failed" ? "alert" : "status"} className="break-words text-sm">
      {operation.checkoutName}: {operation.error ?? "Linking..."}
    </p>)}
  </section>
}

function LinkDialog({ candidate, retry, gateway, onStart }: {
  candidate?: Candidate
  retry?: string
  gateway: Gateway
  onStart: (operation: CheckoutOperation) => void
}) {
  const id = useId()
  const [open, setOpen] = useState(false)
  const [busy, setBusy] = useState(false)
  const [error, setError] = useState("")
  const [url, setUrl] = useState("")
  const [name, setName] = useState<string>()
  const [shortKey, setShortKey] = useState<string>()
  const defaultName = retry ?? candidate?.name ?? suggestedCheckoutName(url)
  const label = candidate ? retry ? "Link again" : "Link" : "Link by URL"
  async function submit(event: FormEvent<HTMLFormElement>) {
    event.preventDefault()
    if (busy) return
    const values = new FormData(event.currentTarget)
    const name = String(values.get("name") ?? "").trim()
    const shortKey = String(values.get("shortKey") ?? "").trim()
    const source = candidate ? { connectionId: candidate.connectionId, locator: candidate.locator }
      : { url: String(values.get("url") ?? "").trim() }
    const request: RepositoryLinkRequest = { ...source, name, shortKey }
    setBusy(true)
    setError("")
    try {
      onStart(await gateway.linkRepository(request))
      setOpen(false)
    } catch (failure) {
      setError(errorMessage(failure, "Epic could not start the clone."))
    } finally {
      setBusy(false)
    }
  }

  return <Dialog open={open} onOpenChange={value => {
    if (busy) return
    setOpen(value)
    setError("")
    setUrl("")
    setName(undefined)
    setShortKey(undefined)
  }}>
    <DialogTrigger asChild><Button variant="outline" type="button" size="sm"
      aria-label={candidate ? `${label} ${candidate.name}` : label}>{label}</Button></DialogTrigger>
    <DialogContent showCloseButton={!busy}>
      <DialogHeader><DialogTitle>Link repository</DialogTitle>
        <DialogDescription>Epic clones the repository into this workspace using your Git sign-in.</DialogDescription>
      </DialogHeader>
      <form className="space-y-4" onSubmit={submit}>
        {!candidate && <div className="grid gap-1.5"><Label htmlFor={id + "-url"}>Repository URL</Label>
          <Input id={id + "-url"} name="url" type="url" required autoComplete="url" value={url} onChange={event => setUrl(event.target.value)} /></div>}
        <div className="grid gap-1.5"><Label htmlFor={id + "-name"}>Checkout name</Label>
          <Input id={id + "-name"} name="name" required maxLength={100} value={name ?? defaultName} onChange={event => setName(event.target.value)} /></div>
        <div className="grid gap-1.5"><Label htmlFor={id + "-key"}>Short key</Label>
          <Input id={id + "-key"} name="shortKey" required value={shortKey ?? name ?? defaultName} onChange={event => setShortKey(event.target.value)} /></div>
        {error && <p role="alert" className="text-sm">{error}</p>}
        <DialogFooter>
          <DialogClose asChild><Button variant="outline" type="button" disabled={busy}>Cancel</Button></DialogClose>
          <Button variant="contrast" type="submit" disabled={busy}>{busy ? "Starting clone..." : "Link"}</Button>
        </DialogFooter>
      </form>
    </DialogContent>
  </Dialog>
}

function suggestedCheckoutName(url: string) {
  try {
    const path = new URL(url).pathname.replace(/\/+$/, "")
    const name = decodeURIComponent(path.split("/").at(-1) ?? "").replace(/\.git$/i, "")
    return name.replace(/[^\w.-]/g, "-").replace(/^[.-]+|[.]+$/g, "").slice(0, 100)
  } catch {
    return ""
  }
}
