import { createCell } from "./cell.ts"
import {
  asksToCompareAgain, failureMessage, type CompareRequest, type IndexComparison, type IndexTransfer, type LocalCopyTools,
} from "./local-copy.ts"

/**
 * A publish as its dialog shows it. `review` is the list the person confirms: what would be sent and what would be
 * left. `replaced` says that this list took the place of one that no longer matched the two places.
 */
type PublishState =
  | { phase: "comparing" }
  | { phase: "review"; comparison: IndexComparison; replaced: boolean; error?: string }
  | { phase: "publishing"; comparison: IndexComparison }
  | { phase: "done"; result: IndexTransfer }
  | { phase: "failed"; error: string }

/**
 * Publishes one index, or one dossier that changed in both places with the choice to publish this PC's version.
 * `onSettled` runs after every attempt, so the page compares again and its marks are current.
 */
export function createPublishFlow(tools: Pick<LocalCopyTools, "compare" | "publish">, request: CompareRequest, onSettled: () => void) {
  const state = createCell<PublishState>({ phase: "comparing" })
  let run = 0
  let comparing: AbortController | undefined

  async function compare(replaced: boolean) {
    const mine = ++run
    const reading = new AbortController()
    comparing = reading
    state.set({ phase: "comparing" })
    try {
      const comparison = await tools.compare(request, reading.signal)
      if (mine === run) state.set({ phase: "review", comparison, replaced })
    } catch (failure) {
      if (mine === run) state.set({ phase: "failed", error: failureMessage(failure, "Could not compare this index with the host.") })
    }
  }

  async function publish() {
    const current = state.get()
    if (current.phase !== "review" || !current.comparison.plan) return
    const { comparison } = current
    const plan = current.comparison.plan
    const mine = ++run
    state.set({ phase: "publishing", comparison })
    try {
      let result = await tools.publish(plan)
      // The person said yes to this list in the dialog. A server that could not ask through the client gets that answer.
      if (result.requiresConfirmation) result = await tools.publish(plan, true)
      if (result.requiresConfirmation) throw new Error("Epic still asks to confirm this publish. Nothing was sent.")
      onSettled()
      if (mine === run) state.set({ phase: "done", result })
    } catch (failure) {
      onSettled()
      if (mine !== run) return
      // The plan no longer matches the two places. The person confirms the new list before anything is sent.
      if (asksToCompareAgain(failure)) await compare(true)
      else state.set({ phase: "review", comparison, replaced: false, error: failureMessage(failure, "Could not publish.") })
    }
  }

  return {
    subscribe: state.subscribe,
    getSnapshot: state.get,
    /** Compares and shows the list. Also the way to the rest after a publish that stopped. */
    start: () => compare(false),
    /** Sends the list under review. The call is the person's yes to that list. */
    publish,
    /**
     * Ends the run when the person cancels or leaves the page. A publish that was sent cannot be recalled: it goes on,
     * and its state waits for the answer.
     * @returns Whether the run ended. False while a publish is on its way.
     */
    cancel(): boolean {
      if (state.get().phase === "publishing") return false
      run++
      comparing?.abort()
      return true
    },
  }
}

export type PublishFlow = ReturnType<typeof createPublishFlow>
