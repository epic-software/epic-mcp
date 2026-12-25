import { useEffect, useId, useRef, useState, type FormEvent, type RefObject } from "react"
import { Trash2 } from "lucide-react"
import { errorMessage } from "@epic/web-features/errors"
import { useToolRead } from "@epic/web-features/tool-read"
import { Button } from "@epic/web-ui/components/button"
import { Input } from "@epic/web-ui/components/input"
import { Label } from "@epic/web-ui/components/label"
import { Dialog, DialogClose, DialogContent, DialogDescription, DialogFooter, DialogHeader, DialogTitle, DialogTrigger } from "@epic/web-ui/components/dialog"
import { Tooltip, TooltipContent, TooltipTrigger } from "@epic/web-ui/components/tooltip"
import type { WorktreeRemoval, WorktreeStart } from "./workspace-contracts"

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
          <Button variant="contrast" type="submit" disabled={busy}>{busy ? "Creating..." : "Create worktree"}</Button>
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
        {preview.data?.eligible && !error && <Button variant="contrast" type="button" disabled={busy || disabled} onClick={() => void confirm()}>
          {busy ? "Adopting..." : "Adopt"}
        </Button>}
      </DialogFooter>
    </DialogContent>
  </Dialog>
}

type Deletion = { receipt?: string; remainingWork?: readonly string[]; outsideWorktrees?: readonly string[]; cleanupError?: string | null }

export function ConfirmCheckoutDelete({ title, description, remove, label, triggerText, onRemoved, focusAfterRemoval }: {
  title: string
  description: string
  label: string
  triggerText?: string
  remove: (receipt?: string) => Promise<Deletion>
  onRemoved: (result: Deletion) => void
  focusAfterRemoval: RefObject<HTMLElement | null>
}) {
  const [open, setOpen] = useState(false)
  const [busy, setBusy] = useState(false)
  const [error, setError] = useState("")
  const [confirmation, setConfirmation] = useState<Deletion>()
  const cancel = useRef<HTMLButtonElement>(null)
  const removed = useRef(false)
  const hasLocalWork = Boolean(confirmation?.remainingWork?.length)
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
        removed.current = true
        setOpen(false)
        onRemoved(result)
      }
    } catch (failure) {
      setError(errorMessage(failure, "Epic could not delete this checkout."))
    } finally {
      setBusy(false)
    }
  }

  const trigger = <DialogTrigger asChild><Button variant="ghost" type="button" size={triggerText ? "sm" : "icon-sm"} aria-label={label}>
    <Trash2 aria-hidden />{triggerText}
  </Button></DialogTrigger>
  return <Dialog open={open} onOpenChange={value => {
    if (busy) return
    if (value) removed.current = false
    setOpen(value)
    setConfirmation(undefined)
    setError("")
  }}>
    {triggerText ? trigger : <Tooltip><TooltipTrigger asChild>{trigger}</TooltipTrigger><TooltipContent>{label}</TooltipContent></Tooltip>}
    <DialogContent showCloseButton={!busy} onOpenAutoFocus={event => {
      if (cancel.current) {
        event.preventDefault()
        cancel.current.focus()
      }
    }} onCloseAutoFocus={event => {
      if (removed.current && focusAfterRemoval.current) {
        event.preventDefault()
        focusAfterRemoval.current.focus({ preventScroll: true })
      }
    }}>
      <DialogHeader><DialogTitle>{hasLocalWork ? "Discard local work?" : confirmation?.outsideWorktrees?.length ? "Delete with outside worktrees?" : title}</DialogTitle>
        <DialogDescription>{hasLocalWork ? "Deleting this checkout will discard the local work listed below."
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
          {busy ? "Deleting..." : hasLocalWork ? "Discard and delete" : confirmation ? "Continue deletion" : "Delete"}
        </Button>
      </DialogFooter>
    </DialogContent>
  </Dialog>
}

export function RemoveMissingWorktree({ branch, review, remove, onRemoved, onReconcile, focusAfterRemoval }: {
  branch: string
  review: (signal: AbortSignal) => Promise<WorktreeRemoval>
  remove: (receipt: string) => Promise<WorktreeRemoval>
  onRemoved: (notice: { cleanupError?: string | null }) => void
  onReconcile: () => void
  focusAfterRemoval: RefObject<HTMLElement | null>
}) {
  const [open, setOpen] = useState(false)
  const [busy, setBusy] = useState(false)
  const [changed, setChanged] = useState(false)
  const [error, setError] = useState("")
  const cancel = useRef<HTMLButtonElement>(null)
  const trigger = useRef<HTMLButtonElement>(null)
  const removed = useRef(false)
  const preview = useToolRead(open ? [branch] : null, async signal => {
    const result = await review(signal)
    if (!result.confirmation) throw new Error("Epic could not prepare the worktree removal preview.")
    return result
  })
  const label = `Remove worktree entry ${branch}`

  async function confirm() {
    const receipt = preview.data?.confirmation
    if (!receipt || busy) return
    setBusy(true)
    setError("")
    try {
      const result = await remove(receipt)
      if (result.removed) {
        removed.current = true
        setOpen(false)
        onRemoved(result)
      } else if (result.confirmation) {
        preview.update(result)
        setChanged(true)
      } else {
        throw new Error("Epic could not remove this worktree entry.")
      }
    } catch (failure) {
      setError(errorMessage(failure, "Epic could not remove this worktree entry."))
      onReconcile()
    } finally {
      setBusy(false)
    }
  }

  useEffect(() => {
    if (changed && !busy) cancel.current?.focus()
  }, [busy, changed])

  return <Dialog open={open} onOpenChange={value => {
    if (busy) return
    if (value) removed.current = false
    setOpen(value)
    setChanged(false)
    setError("")
  }}>
    <Tooltip><TooltipTrigger asChild>
      <DialogTrigger asChild><Button ref={trigger} variant="ghost" type="button" size="icon-sm" aria-label={label}><Trash2 aria-hidden /></Button></DialogTrigger>
    </TooltipTrigger><TooltipContent>{label}</TooltipContent></Tooltip>
    <DialogContent showCloseButton={!busy} onOpenAutoFocus={event => {
      if (cancel.current) {
        event.preventDefault()
        cancel.current.focus()
      }
    }} onCloseAutoFocus={event => {
      if ((removed.current || !trigger.current?.isConnected) && focusAfterRemoval.current) {
        event.preventDefault()
        focusAfterRemoval.current.focus({ preventScroll: true })
      }
    }}>
      <DialogHeader>
        <DialogTitle>{changed ? "Review updated worktree entry" : "Remove missing worktree entry?"}</DialogTitle>
        <DialogDescription>
          Remove the Git registration for {branch}. Files at the former checkout path stay where they are.
          Removing the entry discards staged changes. If the folder comes back, it will no longer open as a Git worktree.
        </DialogDescription>
      </DialogHeader>
      {preview.status === "idle" || preview.status === "loading" ? <p role="status" className="text-sm">Checking Git metadata...</p> : null}
      {changed && <p role="alert" className="text-sm">Git metadata changed. Review the current entry and confirm again.</p>}
      {preview.data?.localWork.length ? <ul className="list-disc space-y-1 ps-5 text-sm wrap-anywhere">
        {preview.data.localWork.map(detail => <li key={detail}>{detail}</li>)}
      </ul> : null}
      {preview.error && <p role="alert" className="text-sm">{preview.error.message}</p>}
      {error && <p role="alert" className="text-sm">{error}</p>}
      <DialogFooter>
        <DialogClose asChild><Button ref={cancel} variant="outline" type="button" disabled={busy}>Cancel</Button></DialogClose>
        {preview.error || error ? <Button type="button" onClick={() => { setError(""); preview.reload() }}>Retry preview</Button>
          : <Button variant="destructive" type="button" disabled={preview.status !== "ready" || !preview.data?.confirmation || busy} onClick={() => void confirm()}>
            {busy ? "Removing..." : "Remove entry"}
          </Button>}
      </DialogFooter>
    </DialogContent>
  </Dialog>
}
