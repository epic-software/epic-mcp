import { createCell } from "./cell.ts"
import {
  asksToCompareAgain, failureMessage, storedNothing, type CompareRequest, type IndexComparison, type IndexTransfer, type LocalCopyTools,
} from "./local-copy.ts"

/** What the earlier attempts of a dialog mean for what it says now. */
type Earlier = {
  /** The failure of a publish whose answer was lost. Some of that publish may be on the host. */
  lost?: string
  /** No attempt of this dialog can have sent anything. Only then does the dialog say that nothing was sent. */
  nothingSent: boolean
}

/**
 * A publish as its dialog shows it. `review` is the list the person confirms: what would be sent and what would be
 * left. `replaced` says that this list took the place of one that no longer matched the two places. `asking` waits for
 * the person's yes to the question of the server, which asks it here when it cannot ask through the client.
 */
type PublishState =
  | { phase: "comparing" }
  | { phase: "review"; comparison: IndexComparison; replaced: boolean; error?: string } & Earlier
  | { phase: "asking"; comparison: IndexComparison; question: string } & Earlier
  | { phase: "publishing"; comparison: IndexComparison }
  | { phase: "done"; result: IndexTransfer }
  | { phase: "failed"; error: string } & Earlier

/** What the dialog says above its list about an earlier attempt, or nothing when there is nothing to say. */
export function publishNotice(state: PublishState): string | undefined {
  if (state.phase !== "review" && state.phase !== "asking" && state.phase !== "failed") return undefined
  if (state.lost !== undefined) return "The answer to the last publish was lost, so some of it may be on the host."
    + (state.phase === "failed" ? "" : " This is what differs now.")
  if (state.phase !== "review" || !state.replaced) return undefined
  return state.nothingSent ? "Something changed after the last list was made, and nothing was sent. This is the new list."
    : "Something changed after the last list was made. This is the new list."
}

/**
 * Publishes one index, or one dossier that changed in both places with the choice to publish this PC's version.
 * `onSettled` runs after every attempt that may have sent something, so the page compares again and its marks are
 * current. An attempt that the server answers with a question sent nothing. After an attempt whose answer was lost the
 * flow compares again by itself, and remembers the loss until a publish is answered.
 */
export function createPublishFlow(tools: Pick<LocalCopyTools, "compare" | "publish">, request: CompareRequest, onSettled: () => void) {
  const state = createCell<PublishState>({ phase: "comparing" })
  let run = 0
  let ended = false
  let comparing: AbortController | undefined
  let lost: string | undefined
  let nothingSent = true
  const earlier = (): Earlier => ({ nothingSent, ...(lost === undefined ? {} : { lost }) })

  async function compare(replaced: boolean) {
    if (ended) return
    const mine = ++run
    const reading = new AbortController()
    comparing = reading
    state.set({ phase: "comparing" })
    try {
      const comparison = await tools.compare(request, reading.signal)
      if (mine === run) state.set({ phase: "review", comparison, replaced, ...earlier() })
    } catch (failure) {
      if (mine === run) state.set({ phase: "failed", error: failureMessage(failure, "Could not compare this index with the host."), ...earlier() })
    }
  }

  async function send(comparison: IndexComparison, confirmed: boolean) {
    const { plan } = comparison
    if (!plan || ended) return
    const mine = ++run
    state.set({ phase: "publishing", comparison })
    try {
      const result = await (confirmed ? tools.publish(plan, true) : tools.publish(plan))
      if (result.requiresConfirmation) {
        // This attempt sent nothing. Each time the server asks, the person reads its question and answers it: no earlier yes counts.
        if (mine !== run) return
        state.set(result.question?.trim() ? { phase: "asking", comparison, question: result.question, ...earlier() }
          : { phase: "review", comparison, replaced: false, ...earlier(),
            error: "Epic asks to confirm this publish and gave no question." + (nothingSent ? " Nothing was sent." : "") })
        return
      }
      // This answer says what each thing came to, also what a lost answer left open.
      lost = undefined
      nothingSent = false
      onSettled()
      if (mine === run) state.set({ phase: "done", result })
    } catch (failure) {
      const refused = storedNothing(failure)
      const message = failureMessage(failure, "Could not publish.")
      if (!refused) {
        lost = message
        nothingSent = false
      }
      onSettled()
      if (mine !== run) return
      // What the two places hold is no longer what the list says: the plan does not match it, or some of it may have
      // been sent. The person confirms the new list before anything is sent.
      if (!refused || asksToCompareAgain(failure)) await compare(refused)
      // The message is about this attempt. An earlier one may have sent something.
      else state.set({ phase: "review", comparison, replaced: false, error: nothingSent ? message : "The next publish was refused. " + message, ...earlier() })
    }
  }

  return {
    subscribe: state.subscribe,
    getSnapshot: state.get,
    /** Compares and shows the list. Also the way to the rest after a publish that stopped. */
    start: () => compare(false),
    /** Asks the server to send the list under review. The server can have a question of its own before it sends anything. */
    async publish() {
      const current = state.get()
      if (current.phase === "review") await send(current.comparison, false)
    },
    /** Sends the list after the person's yes to the question of the server. */
    async confirm() {
      const current = state.get()
      if (current.phase === "asking") await send(current.comparison, true)
    },
    /**
     * Ends the flow when the person cancels or leaves the page. Nothing is compared or sent after it, whatever is still
     * clicked. A publish that was sent cannot be recalled: it goes on, and its state waits for the answer.
     * @returns Whether the flow ended. False while a publish is on its way.
     */
    cancel(): boolean {
      if (state.get().phase === "publishing") return false
      ended = true
      run++
      comparing?.abort()
      return true
    },
  }
}

export type PublishFlow = ReturnType<typeof createPublishFlow>
