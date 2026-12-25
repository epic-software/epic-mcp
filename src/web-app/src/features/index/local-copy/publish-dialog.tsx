import { useSyncExternalStore } from "react"
import { Alert, AlertDescription } from "@epic/web-ui/components/alert"
import { Button } from "@epic/web-ui/components/button"
import { Dialog, DialogContent, DialogDescription, DialogFooter, DialogHeader, DialogTitle } from "@epic/web-ui/components/dialog"
import { unfinished, withoutPlan } from "./local-copy"
import { publishNotice, type PublishFlow } from "./publish-flow"
import { TransferReport, TransferSteps } from "./transfer-report"

/**
 * Shows what a publish would send and what it would leave, and publishes it when the person asks for it. When the server
 * answers with a question, the dialog shows that question as it came and waits for the person's yes to it.
 */
export function PublishDialog({ title, flow, onClose }: { title: string; flow: PublishFlow; onClose: () => void }) {
  const state = useSyncExternalStore(flow.subscribe, flow.getSnapshot)
  const busy = state.phase === "publishing"
  const notice = publishNotice(state)
  const listed = state.phase === "review" || state.phase === "asking" || state.phase === "publishing" ? state.comparison : undefined
  return <Dialog open onOpenChange={open => { if (!open && !busy) onClose() }}>
    <DialogContent className="knowledge-index-dialog-content" showCloseButton={!busy}>
      <DialogHeader>
        <DialogTitle>{title}</DialogTitle>
        <DialogDescription>{state.phase === "done" ? "What happened to each thing of this index."
          : "Publishing sends what is on this PC to the host. Everyone who signs in to the host can read it."}</DialogDescription>
      </DialogHeader>
      {state.phase === "comparing" && <p role="status" className="text-sm text-muted-foreground">Comparing this PC with the host…</p>}
      {notice && <p role="status" className="text-sm font-medium">{notice}</p>}
      {(state.phase === "review" || state.phase === "asking") && state.lost !== undefined &&
        <Alert variant="destructive" role="alert"><AlertDescription>{state.lost}</AlertDescription></Alert>}
      {state.phase === "failed" && <Alert variant="destructive" role="alert"><AlertDescription>{state.error}</AlertDescription></Alert>}
      {state.phase === "review" && state.error && <Alert variant="destructive" role="alert"><AlertDescription>{state.error}</AlertDescription></Alert>}
      {listed && <div className="space-y-4">
        {!listed.plan && <p className="text-sm">{withoutPlan(listed)}</p>}
        <TransferSteps title="Will be sent" steps={listed.wouldSend} among={listed.things} sends={listed.things} />
        <TransferSteps title="Will be left as it is" steps={listed.wouldLeave} among={listed.things} />
      </div>}
      {state.phase === "asking" && <Alert role="alert"><AlertDescription>
        <p className="wrap-anywhere text-foreground">{state.question}</p>
        {state.nothingSent && <p>Nothing was sent yet.</p>}
      </AlertDescription></Alert>}
      {state.phase === "done" && <TransferReport result={state.result} done="Sent" alreadyThere="Already on the host"
        nothing="There was nothing to send." rest="What is listed as sent is on the host. Publish again to send the rest." />}
      {busy && <p role="status" className="text-sm text-muted-foreground">Publishing… Your client may ask you to confirm.</p>}
      <DialogFooter>
        <Button type="button" variant="outline" disabled={busy} onClick={onClose}>{listed?.plan ? "Cancel" : "Close"}</Button>
        {state.phase === "failed" && <Button variant="contrast" type="button" onClick={() => void flow.start()}>Try again</Button>}
        {state.phase === "asking" && <Button variant="contrast" key="confirm" type="button" onClick={() => void flow.confirm()}>Yes, publish</Button>}
        {listed?.plan && state.phase !== "asking" && <Button variant="contrast" key="publish" type="button" disabled={busy} onClick={() => void flow.publish()}>{busy ? "Publishing…" : "Publish"}</Button>}
        {state.phase === "done" && unfinished(state.result) && <Button variant="contrast" type="button" onClick={() => void flow.start()}>Publish the rest</Button>}
      </DialogFooter>
    </DialogContent>
  </Dialog>
}
