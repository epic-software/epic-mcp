import { useEffect, useId, useRef, useState, type FormEvent } from "react"
import { Trash2 } from "lucide-react"
import { errorMessage } from "@epic/web-ui/tools"
import { useToolRead } from "@epic/web-ui/tool-read"
import { Button } from "@epic/web-ui/components/button"
import { Input } from "@epic/web-ui/components/input"
import { Label } from "@epic/web-ui/components/label"
import { Dialog, DialogClose, DialogContent, DialogDescription, DialogFooter, DialogHeader, DialogTitle, DialogTrigger } from "@epic/web-ui/components/dialog"
import type { WorktreeStart } from "./workspace-contracts"

export function CreateWorktree({ create }: { create: (start: WorktreeStart) => Promise<void> }) {
  const id = useId()
  const [open, setOpen] = useState(false)
  const [newBranch, setNewBranch] = useState(false)
  const [busy, setBusy] = useState(false)
  const [error, setError] = useState("")

  async function submit(event: FormEvent<HTMLFormElement>) {
    event.preventDefault()
    if (busy) return
    const values = new FormData(event.currentTarget)
    const branch = String(values.get("branch") ?? "").trim()
    const from = String(values.get("from") ?? "").trim()
    setBusy(true)
    setError("")
    try {
      await create(newBranch ? { newBranch: branch, from } : { branch })
      setOpen(false)
    } catch (failure) {
      setError(errorMessage(failure, "Epic could not create the worktree."))
    } finally {
      setBusy(false)
    }
  }

  return <Dialog open={open} onOpenChange={value => {
    if (busy) return
    setOpen(value)
    setNewBranch(false)
    setError("")
  }}>
    <DialogTrigger asChild><Button variant="outline" type="button" size="sm">New worktree</Button></DialogTrigger>
    <DialogContent showCloseButton={!busy}>
      <DialogHeader><DialogTitle>New worktree</DialogTitle>
        <DialogDescription>Choose an existing branch or create a branch from a local ref.</DialogDescription>
      </DialogHeader>
      <form className="space-y-4" onSubmit={submit}>
        <label className="flex items-center gap-2 text-sm"><input type="checkbox" checked={newBranch}
          onChange={event => setNewBranch(event.target.checked)} />Create a new branch</label>
        <div className="grid gap-1.5"><Label htmlFor={id + "-branch"}>{newBranch ? "New branch name" : "Branch name"}</Label>
          <Input id={id + "-branch"} name="branch" required /></div>
        {newBranch && <div className="grid gap-1.5"><Label htmlFor={id + "-from"}>Start from</Label>
          <Input id={id + "-from"} name="from" defaultValue="HEAD" required /></div>}
        {error && <p role="alert" className="text-sm">{error}</p>}
        <DialogFooter>
          <DialogClose asChild><Button variant="outline" type="button" disabled={busy}>Cancel</Button></DialogClose>
          <Button type="submit" disabled={busy}>{busy ? "Creating..." : "Create worktree"}</Button>
        </DialogFooter>
      </form>
    </DialogContent>
  </Dialog>
}

export function AdoptCheckout({ disabled, check, adopt, onAdopted }: {
  disabled: boolean
  check: (signal: AbortSignal) => Promise<{ eligible: boolean; reason: string | null }>
  adopt: () => Promise<unknown>
  onAdopted: () => void
}) {
  const [open, setOpen] = useState(false)
  const [busy, setBusy] = useState(false)
  const [error, setError] = useState("")
  const preview = useToolRead(open ? ["workspace_repository_adoption_preview"] : null, check)

  async function confirm() {
    if (busy || disabled || !preview.data?.eligible) return
    setBusy(true)
    try {
      await adopt()
      setOpen(false)
      onAdopted()
    } catch (failure) {
      setError(errorMessage(failure, "Epic could not adopt this checkout."))
    } finally {
      setBusy(false)
    }
  }

  return <Dialog open={open} onOpenChange={value => {
    if (busy) return
    setOpen(value)
    setError("")
  }}>
    <DialogTrigger asChild><Button variant="outline" type="button" size="sm" disabled={disabled}>Check adoption</Button></DialogTrigger>
    <DialogContent showCloseButton={false}>
      <DialogHeader><DialogTitle>Check adoption</DialogTitle>
        <DialogDescription>Verify the managed clone before switching this repository to it.</DialogDescription>
      </DialogHeader>
      {preview.status === "loading" && <p role="status" className="text-sm text-muted-foreground">Checking the checkout origins...</p>}
      {preview.data?.reason && <p role="status" className="text-sm">{preview.data.reason}</p>}
      {(error || preview.error) && <p role="alert" className="text-sm">{error || preview.error?.message}</p>}
      <DialogFooter>
        <DialogClose asChild><Button variant="outline" type="button" disabled={busy}>Close</Button></DialogClose>
        {preview.data?.eligible && !error && <Button type="button" disabled={busy || disabled} onClick={() => void confirm()}>
          {busy ? "Adopting..." : "Adopt"}
        </Button>}
      </DialogFooter>
    </DialogContent>
  </Dialog>
}

type Deletion = { receipt?: string; remainingWork?: readonly string[]; outsideWorktrees?: readonly string[]; cleanupError?: string | null }

export function ConfirmCheckoutDelete({ title, description, remove, label, onRemoved, removeEntry = false }: {
  title: string
  description: string
  label: string
  remove: (receipt?: string) => Promise<Deletion>
  onRemoved: (result: Deletion) => void
  removeEntry?: boolean
}) {
  const [open, setOpen] = useState(false)
  const [busy, setBusy] = useState(false)
  const [error, setError] = useState("")
  const [confirmation, setConfirmation] = useState<Deletion>()
  const cancel = useRef<HTMLButtonElement>(null)
  const hasLocalWork = Boolean(confirmation?.remainingWork?.length)
  const action = removeEntry ? "Remove entry" : "Delete"
  useEffect(() => {
    if (confirmation) cancel.current?.focus()
  }, [confirmation])

  async function confirm() {
    if (busy) return
    setBusy(true)
    setError("")
    try {
      const result = await remove(confirmation?.receipt)
      if (result.receipt) {
        setConfirmation(result)
      } else {
        setOpen(false)
        onRemoved(result)
      }
    } catch (failure) {
      setError(errorMessage(failure, removeEntry ? "Epic could not remove this worktree entry." : "Epic could not delete this checkout."))
    } finally {
      setBusy(false)
    }
  }

  return <Dialog open={open} onOpenChange={value => {
    if (busy) return
    setOpen(value)
    setConfirmation(undefined)
    setError("")
  }}>
    <DialogTrigger asChild><Button variant="ghost" type="button" size="icon-sm" aria-label={label} title={label}>
      <Trash2 aria-hidden />
    </Button></DialogTrigger>
    <DialogContent showCloseButton={!busy} onOpenAutoFocus={event => {
      if (cancel.current) {
        event.preventDefault()
        cancel.current.focus()
      }
    }}>
      <DialogHeader><DialogTitle>{removeEntry ? title : hasLocalWork ? "Discard local work?" : confirmation?.outsideWorktrees?.length ? "Delete with outside worktrees?" : title}</DialogTitle>
        <DialogDescription>{removeEntry ? description : hasLocalWork ? "Deleting this checkout will discard the local work listed below."
          : confirmation?.outsideWorktrees?.length ? "The listed outside worktrees keep their files and lose access to this repository's Git data."
            : confirmation ? "The checkout changed. Review the current state before continuing." : description}</DialogDescription>
      </DialogHeader>
      {hasLocalWork && <ul className="max-h-48 list-disc space-y-1 overflow-y-auto break-all pl-5 text-sm">
        {confirmation?.remainingWork?.map((detail, index) => <li key={JSON.stringify([index, detail])}>{detail}</li>)}
      </ul>}
      {Boolean(confirmation?.outsideWorktrees?.length) && <div className="space-y-1 text-sm">
        {hasLocalWork && <p>These outside worktrees keep their files and lose access to this repository's Git data.</p>}
        <ul className="max-h-48 list-disc space-y-1 overflow-y-auto break-all pl-5">
          {confirmation?.outsideWorktrees?.map((name, index) => <li key={JSON.stringify([index, name])}>{name}</li>)}
        </ul>
      </div>}
      {error && <p role="alert" className="text-sm">{error}</p>}
      <DialogFooter><DialogClose asChild>
        <Button ref={cancel} variant="outline" type="button" disabled={busy}>Cancel</Button>
      </DialogClose>
        <Button variant="destructive" type="button" disabled={busy} onClick={() => void confirm()}>
          {removeEntry ? busy ? "Removing..." : confirmation ? "Confirm removal" : action
            : busy ? "Deleting..." : hasLocalWork ? "Discard and delete" : confirmation ? "Continue deletion" : action}
        </Button>
      </DialogFooter>
    </DialogContent>
  </Dialog>
}
