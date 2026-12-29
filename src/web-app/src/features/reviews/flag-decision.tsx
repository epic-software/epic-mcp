import { useEffect, useRef, useState } from "react"
import { Button } from "@epic/web-ui/components/button"
import { belowPageHeader } from "@epic/web-ui/chrome/page"
import { Dialog, DialogClose, DialogContent, DialogDescription, DialogFooter, DialogHeader, DialogTitle, DialogTrigger } from "@epic/web-ui/components/dialog"

import { canDecideFlag } from "./finding-navigation"
import type { FlagDecisionAttempt, FlagDecisionReceipt, FlagVerdict } from "./review-contracts"
import { ReviewDecisionConflict } from "./review-feed"
import type { ReadStatus } from "./review-state"
import type { ReviewRowViewModel } from "./findings"

interface DecisionState {
  flagId?: string
  revisionId?: string
  saving?: "verdict" | "check"
  error: string
  /** The Dismiss question is open. It belongs to one evidence revision. */
  confirming: boolean
  /** Counts settled requests, so focus can move once the page shows the result. */
  settled: number
}

const freshState = (flag: ReviewRowViewModel | null): DecisionState =>
  ({ flagId: flag?.id, revisionId: flag?.content.id, error: "", confirming: false, settled: 0 })

/** Moves focus to the Flag title, or to Check decision status, when the control that had it is gone or disabled. */
function focusDecisionResult(retry: HTMLButtonElement | null) {
  const title = document.getElementById("flag-title")
  const active = document.activeElement
  if (active && active !== document.body && active !== title && !active.matches(":disabled")) return
  ;(retry ?? title)?.focus()
}

/** The verdict state of an open Flag. Its verdicts sit in the page header, and its messages and status check in the Flag article. */
export function useFlagDecision(flag: ReviewRowViewModel | null, detailStatus: ReadStatus, attempt: Readonly<FlagDecisionAttempt> | undefined,
  onDecide: (id: string, verdict: FlagVerdict, expectedRevisionId: string) => Promise<FlagDecisionReceipt>) {
  const [state, setState] = useState(() => freshState(flag))
  const retry = useRef<HTMLButtonElement>(null)
  const revisionId = flag?.content.id
  // Another Flag starts over. Another revision closes the Dismiss question, so a later refresh cannot reopen it.
  if (state.flagId !== flag?.id) setState(freshState(flag))
  else if (state.revisionId !== revisionId) setState({ ...state, revisionId, confirming: false })
  useEffect(() => { if (state.settled) focusDecisionResult(retry.current) }, [state.settled])

  const raised = flag?.flagState === "Raised" ? flag : undefined
  const canDecide = raised !== undefined && canDecideFlag(raised, detailStatus === "ready")
  const disabled = Boolean(attempt) || state.saving !== undefined || !canDecide
  const unconfirmed = raised && attempt && state.saving !== "verdict" ? attempt : undefined

  async function decide(verdict: FlagVerdict) {
    if (!raised || state.saving || (attempt ? attempt.verdict !== verdict : !canDecide)) return
    const id = raised.id
    const update = (change: (current: DecisionState) => Partial<DecisionState>) =>
      setState(current => current.flagId === id ? { ...current, ...change(current) } : current)
    update(() => ({ saving: attempt ? "check" : "verdict", error: "" }))
    try {
      await onDecide(id, verdict, attempt?.expectedRevisionId ?? raised.content.id)
    } catch (failure) {
      const error = failure instanceof ReviewDecisionConflict ? "This Flag already has a saved or pending decision. Refresh reviews."
        : failure instanceof Error ? failure.message : "Could not save the Flag decision."
      update(() => ({ error }))
    } finally {
      update(current => ({ saving: undefined, settled: current.settled + 1 }))
    }
  }

  return {
    flag: raised, disabled, unconfirmed, retry, decide,
    saving: state.saving,
    error: raised ? state.error : "",
    confirming: raised !== undefined && state.confirming,
    setConfirming: (confirming: boolean) => setState(current => ({ ...current, confirming })),
  }
}

export type FlagDecisionState = ReturnType<typeof useFlagDecision>

/** The verdict controls of a raised Flag. They sit in the page header, so they stay in reach at any scroll position. */
export function FlagDecision({ decision }: { decision: FlagDecisionState }) {
  const { flag, disabled, decide } = decision
  if (!flag) return null

  return <div role="group" aria-label="Flag decision" className="flex min-w-0 flex-wrap items-center gap-2">
    <Dialog open={decision.confirming} onOpenChange={decision.setConfirming}>
      <DialogTrigger asChild><Button type="button" size="sm" variant="outline" disabled={disabled}>Dismiss</Button></DialogTrigger>
      {/* A disabled Dismiss button cannot take focus back, so the Flag title takes it. */}
      <DialogContent className="sm:max-w-md" onCloseAutoFocus={event => {
        if (!disabled) return
        event.preventDefault()
        focusDecisionResult(null)
      }}>
        <DialogHeader>
          <DialogTitle className="leading-snug wrap-anywhere">Dismiss {flag.displayId ?? flag.id}?</DialogTitle>
          <DialogDescription>It moves to Archive and cannot be reopened.</DialogDescription>
        </DialogHeader>
        <DialogFooter>
          <DialogClose asChild><Button type="button" variant="outline">Cancel</Button></DialogClose>
          <Button type="button" variant="destructive" disabled={disabled} onClick={() => {
            decision.setConfirming(false)
            void decide("Dismissed")
          }}>Dismiss Flag</Button>
        </DialogFooter>
      </DialogContent>
    </Dialog>
    <Button type="button" variant="contrast" size="sm" disabled={disabled} onClick={() => void decide("Accepted")}>Accept</Button>
  </div>
}

/** The status, status check and error of a Flag decision. They sit in the Flag article, so the page header stays short and never covers its evidence. */
export function FlagDecisionMessages({ decision }: { decision: FlagDecisionState }) {
  const { unconfirmed, error, saving, decide } = decision
  if (!unconfirmed && !error) return null
  return <div className="space-y-2 text-sm">
    {unconfirmed && <div className="flex flex-wrap items-center gap-x-3 gap-y-2">
      <p role="status">Decision unconfirmed. Check its status before choosing another verdict.</p>
      <Button ref={decision.retry} type="button" size="sm" variant="outline" className={belowPageHeader} disabled={saving !== undefined}
        onClick={() => void decide(unconfirmed.verdict)}>
        {saving ? "Checking..." : "Check decision status"}
      </Button>
    </div>}
    {error && <p role="alert" className="wrap-anywhere text-destructive">{error}</p>}
  </div>
}
