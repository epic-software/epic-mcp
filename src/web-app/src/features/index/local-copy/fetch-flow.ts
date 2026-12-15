import { createCell } from "./cell.ts"
import { failureMessage, storedNothing, type FetchRequest, type IndexTransfer, type LocalCopyTools } from "./local-copy.ts"

/**
 * A fetch as its dialog shows it. `join` waits for the person when the workspace of the host is not on this PC yet,
 * and `confirm` when the version of the host is to replace a dossier that also changed here. `holdsIndex` says
 * whether this PC holds the index after the run, so that its local page can be opened. `mayHaveStored` says that a
 * fetch failed without a word on what it stored.
 */
type FetchState =
  | { phase: "comparing" }
  | { phase: "join"; busy: boolean; error?: string }
  | { phase: "confirm" }
  | { phase: "fetching" }
  | { phase: "done"; result: IndexTransfer; holdsIndex: boolean }
  | { phase: "failed"; error: string; from: "compare" }
  | { phase: "failed"; error: string; from: "fetch"; mayHaveStored: boolean }

/**
 * Brings an index to this PC, or takes the version of the host for one dossier. `join` registers the workspace of
 * the host on this PC and is absent when this installation cannot do that. `onSettled` runs after every fetch, also one
 * that failed, because that one can have stored something. `onFetched` runs after it with every result. Both run when
 * the state already tells how the fetch ended.
 */
export function createFetchFlow({ tools, request, join, onSettled, onFetched }: {
  tools: Pick<LocalCopyTools, "compare" | "fetch">
  request: FetchRequest
  join?: () => Promise<unknown>
  onSettled?: () => void
  onFetched?: (result: IndexTransfer, holdsIndex: boolean) => void
}) {
  const state = createCell<FetchState>(request.takeHost ? { phase: "confirm" } : { phase: "comparing" })
  let run = 0
  let ended = false
  let comparing: AbortController | undefined
  // A dossier is taken into an index that this PC holds already.
  let onThisPc = Boolean(request.takeHost)

  async function fetch() {
    if (ended) return
    // Nothing starts another run while this one is on its way, and `cancel` leaves it alone.
    run++
    state.set({ phase: "fetching" })
    let result: IndexTransfer
    try {
      result = await tools.fetch(request)
    } catch (failure) {
      state.set({ phase: "failed", error: failureMessage(failure, "Could not bring this to this PC."), from: "fetch", mayHaveStored: !storedNothing(failure) })
      onSettled?.()
      return
    }
    const index = result.steps.filter(step => step.kind === "index")
    // An index that was left, or whose answer was lost, is no copy that can be opened.
    const missing = index.some(step => step.fate === "left" || step.fate === "unconfirmed")
    const holdsIndex = !missing && (onThisPc || result.complete || index.length > 0)
    onThisPc ||= holdsIndex
    state.set({ phase: "done", result, holdsIndex })
    onSettled?.()
    onFetched?.(result, holdsIndex)
  }

  async function start() {
    if (ended) return
    if (request.takeHost) {
      state.set({ phase: "confirm" })
      return
    }
    const mine = ++run
    const reading = new AbortController()
    comparing = reading
    state.set({ phase: "comparing" })
    try {
      const comparison = await tools.compare({ workspaceId: request.workspaceId, shortKey: request.shortKey, forFetch: true }, reading.signal)
      if (mine !== run) return
      onThisPc = comparison.onThisPc
      if (comparison.workspaceOnThisPc) await fetch()
      else state.set({ phase: "join", busy: false })
    } catch (failure) {
      if (mine === run) state.set({ phase: "failed", error: failureMessage(failure, "Could not compare this index with the host."), from: "compare" })
    }
  }

  return {
    subscribe: state.subscribe,
    getSnapshot: state.get,
    /** Finds out whether this PC has the workspace, and fetches when it has. A dossier waits for the person's yes first. */
    start,
    /** The person's yes: to join the workspace and fetch, or to take the version of the host. Also brings the rest after a run that stopped. */
    async proceed() {
      const current = state.get()
      if (current.phase === "confirm" || current.phase === "done") return fetch()
      if (current.phase !== "join" || current.busy || !join || ended) return
      const mine = ++run
      state.set({ phase: "join", busy: true })
      try {
        await join()
      } catch (failure) {
        if (mine === run) state.set({ phase: "join", busy: false, error: failureMessage(failure, "Could not add the workspace to this PC.") })
        return
      }
      if (mine === run) await fetch()
    },
    /**
     * Ends the flow when the person cancels or leaves the page. Nothing is compared, joined or fetched after it, also
     * not when a comparison or a join still answers. A fetch that was sent cannot be recalled: it goes on, and its
     * state waits for the answer.
     * @returns Whether the flow ended. False while a fetch is on its way.
     */
    cancel(): boolean {
      if (state.get().phase === "fetching") return false
      ended = true
      run++
      comparing?.abort()
      return true
    },
    /** Tries the step that failed again. */
    retry() {
      const current = state.get()
      if (current.phase !== "failed") return Promise.resolve()
      return current.from === "compare" ? start() : fetch()
    },
  }
}

export type FetchFlow = ReturnType<typeof createFetchFlow>
