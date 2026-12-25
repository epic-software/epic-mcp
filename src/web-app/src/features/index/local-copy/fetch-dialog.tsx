import { useSyncExternalStore } from "react"
import { Alert, AlertDescription } from "@epic/web-ui/components/alert"
import { Button } from "@epic/web-ui/components/button"
import { Dialog, DialogContent, DialogDescription, DialogFooter, DialogHeader, DialogTitle } from "@epic/web-ui/components/dialog"
import type { FetchFlow } from "./fetch-flow"
import { unfinished, type IndexTransfer } from "./local-copy"
import { TransferReport } from "./transfer-report"

/**
 * Brings an index to this PC, or takes the version of the host for one dossier. It asks before it adds the workspace
 * of the host to this PC, and before the version of the host goes on in place of the person's own.
 */
export function FetchDialog({ title, description, workspaceName, canJoin, flow, onOpenCopy, onClose }: {
  title: string
  description: string
  workspaceName: string
  canJoin: boolean
  flow: FetchFlow
  /** Opens the index on this PC. Absent when its page is already behind this dialog. */
  onOpenCopy?: (result: IndexTransfer) => void
  onClose: () => void
}) {
  const state = useSyncExternalStore(flow.subscribe, flow.getSnapshot)
  const joining = state.phase === "join" && state.busy
  const busy = state.phase === "fetching" || joining
  return <Dialog open onOpenChange={open => { if (!open && !busy) onClose() }}>
    <DialogContent className="knowledge-index-dialog-content" showCloseButton={!busy}>
      <DialogHeader>
        <DialogTitle>{title}</DialogTitle>
        <DialogDescription>{description}</DialogDescription>
      </DialogHeader>
      {state.phase === "comparing" && <p role="status" className="text-sm text-muted-foreground">Comparing this PC with the host…</p>}
      {state.phase === "join" && <div className="space-y-3 text-sm">
        <p>This PC does not have the workspace {workspaceName} of the host yet, and a local copy needs it.</p>
        {canJoin ? <p>Epic can add it with the same ID as on the host and without repositories. A workspace of the same name that you already have stays a separate one.</p>
          : <p>Enable the Workspace module of this installation to add it.</p>}
        {state.error && <Alert variant="destructive" role="alert"><AlertDescription>{state.error}</AlertDescription></Alert>}
      </div>}
      {state.phase === "fetching" && <p role="status" className="text-sm text-muted-foreground">Bringing it to this PC…</p>}
      {state.phase === "failed" && <Alert variant="destructive" role="alert"><AlertDescription>
        <p>{state.error}</p>
        {state.from === "fetch" && state.mayHaveStored && <p>Some of it may be on this PC already. Trying again brings only what is missing.</p>}
      </AlertDescription></Alert>}
      {state.phase === "done" && <TransferReport result={state.result} done="Brought to this PC" alreadyThere="Already on this PC"
        nothing="This PC already had everything." rest="What is listed as brought is on this PC. Try again to bring the rest." />}
      <DialogFooter>
        <Button type="button" variant="outline" disabled={busy} onClick={onClose}>{state.phase === "done" ? "Close" : "Cancel"}</Button>
        {state.phase === "join" && canJoin && <Button variant="contrast" type="button" disabled={busy} onClick={() => void flow.proceed()}>
          {joining ? "Adding…" : "Add the workspace and continue"}</Button>}
        {state.phase === "confirm" && <Button variant="contrast" type="button" onClick={() => void flow.proceed()}>Take the version of the host</Button>}
        {state.phase === "failed" && <Button variant="contrast" type="button" onClick={() => void flow.retry()}>Try again</Button>}
        {state.phase === "done" && (unfinished(state.result) || !state.holdsIndex) &&
          <Button type="button" variant={state.holdsIndex && onOpenCopy ? "outline" : "contrast"} onClick={() => void flow.proceed()}>Try again</Button>}
        {state.phase === "done" && state.holdsIndex && onOpenCopy &&
          <Button variant="contrast" type="button" onClick={() => onOpenCopy(state.result)}>Open the local copy</Button>}
      </DialogFooter>
    </DialogContent>
  </Dialog>
}
