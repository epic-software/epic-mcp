import { useState } from "react"
import { Button } from "@epic/web-ui/components/button"
import { Dialog, DialogClose, DialogContent, DialogDescription, DialogFooter, DialogHeader, DialogTitle, DialogTrigger } from "@epic/web-ui/components/dialog"

import { canDecideFlag } from "./finding-navigation"
import type { FlagDecisionAttempt, FlagDecisionReceipt, FlagVerdict } from "./review-contracts"
import { ReviewDecisionConflict } from "./review-feed"
import type { ReadStatus } from "./review-state"
import type { ReviewRowViewModel } from "./findings"

/** The verdict controls of a raised Flag. They sit in the page header, so they stay in reach at any scroll position. */
export function FlagDecision({ flag, detailStatus, attempt, onDecide }: {
  flag: ReviewRowViewModel
  detailStatus: ReadStatus
  attempt?: Readonly<FlagDecisionAttempt>
  onDecide: (id: string, verdict: FlagVerdict, expectedRevisionId: string) => Promise<FlagDecisionReceipt>
}) {
  const [saving, setSaving] = useState<"verdict" | "check">()
  const [error, setError] = useState("")
  // The dialog asks about the revision it opened on. It closes when a refresh brings another one.
  const [dismissing, setDismissing] = useState<string>()
  if (flag.flagState !== "Raised") return null

  const revisionId = flag.content.id
  const canDecide = canDecideFlag(flag, detailStatus === "ready")
  const disabled = Boolean(attempt) || saving !== undefined || !canDecide
  const unconfirmed = attempt && saving !== "verdict" ? attempt : undefined

  async function decide(verdict: FlagVerdict) {
    if (saving || (attempt ? attempt.verdict !== verdict : !canDecide)) return
    setSaving(attempt ? "check" : "verdict")
    setError("")
    try {
      await onDecide(flag.id, verdict, attempt?.expectedRevisionId ?? revisionId)
    } catch (failure) {
      setError(failure instanceof ReviewDecisionConflict ? "This Flag already has a saved or pending decision. Refresh reviews."
        : failure instanceof Error ? failure.message : "Could not save the Flag decision.")
    } finally {
      setSaving(undefined)
    }
  }

  return <div role="group" aria-label="Flag decision" className="flex min-w-0 flex-wrap items-center gap-2">
    <Dialog open={dismissing === revisionId} onOpenChange={open => setDismissing(open ? revisionId : undefined)}>
      <DialogTrigger asChild><Button type="button" size="sm" variant="outline" disabled={disabled}>Dismiss</Button></DialogTrigger>
      <DialogContent className="sm:max-w-md">
        <DialogHeader>
          <DialogTitle className="leading-snug wrap-anywhere">Dismiss {flag.displayId ?? flag.id}?</DialogTitle>
          <DialogDescription>It moves to Archive and cannot be reopened.</DialogDescription>
        </DialogHeader>
        <DialogFooter>
          <DialogClose asChild><Button type="button" variant="outline">Cancel</Button></DialogClose>
          <Button type="button" variant="destructive" disabled={disabled} onClick={() => {
            setDismissing(undefined)
            void decide("Dismissed")
          }}>Dismiss Flag</Button>
        </DialogFooter>
      </DialogContent>
    </Dialog>
    <Button type="button" size="sm" disabled={disabled} onClick={() => void decide("Accepted")}>Accept</Button>
    {unconfirmed && <Button type="button" size="sm" variant="outline" disabled={saving !== undefined} onClick={() => void decide(unconfirmed.verdict)}>
      {saving ? "Checking..." : "Check decision status"}
    </Button>}
    {unconfirmed && <p role="status" className="text-xs">Decision unconfirmed. Check its status before choosing another verdict.</p>}
    {error && <p role="alert" className="text-xs wrap-anywhere text-destructive">{error}</p>}
  </div>
}
