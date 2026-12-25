import { indexKey, type IndexScope } from "@epic/web-features/knowledge-index/navigation"
import { createCell } from "./cell.ts"
import { failureMessage, refusedWithoutHost, unknownTo, type IndexComparison, type LocalCopyTools, type ShownThings } from "./local-copy.ts"

/** The comparison behind the marks of the Local indexes page of one index. `last` keeps the marks on screen while a new comparison runs. */
export type PageComparison =
  | { phase: "idle" }
  | { phase: "comparing"; index: IndexScope; last?: IndexComparison }
  | { phase: "ready"; index: IndexScope; comparison: IndexComparison }
  | { phase: "failed"; index: IndexScope; error: string; last?: IndexComparison }
  /** The installation has no host. The page shows no marks and no actions, and asks no more. */
  | { phase: "standalone" }

/** The newest comparison a page has, which may be one that a later comparison is about to replace. */
export function lastComparison(state: PageComparison): IndexComparison | undefined {
  if (state.phase === "ready") return state.comparison
  return state.phase === "comparing" || state.phase === "failed" ? state.last : undefined
}

export function createPageComparison(tools: Pick<LocalCopyTools, "compare">) {
  const state = createCell<PageComparison>({ phase: "idle" })
  let request: AbortController | undefined
  let asked: string | undefined

  async function compare(index: IndexScope) {
    const current = state.get()
    if (current.phase === "standalone") return
    request?.abort()
    const mine = new AbortController()
    request = mine
    const last = current.phase !== "idle" && indexKey(current.index) === indexKey(index) ? lastComparison(current) : undefined
    state.set({ phase: "comparing", index, last })
    try {
      const comparison = await tools.compare({ workspaceId: index.workspaceId, shortKey: index.shortKey }, mine.signal)
      if (!mine.signal.aborted) state.set({ phase: "ready", index, comparison })
    } catch (failure) {
      if (mine.signal.aborted) return
      state.set(refusedWithoutHost(failure) ? { phase: "standalone" }
        : { phase: "failed", index, error: failureMessage(failure, "Could not compare this index with the host."), last })
    }
  }

  return {
    subscribe: state.subscribe,
    getSnapshot: state.get,
    /** Compares again when the person asks. */
    compare,
    /** Compares again after a fetch or a publish of an index. A page that went on to another index keeps the comparison it has. */
    async settled(index: IndexScope) {
      const current = state.get()
      if ("index" in current && indexKey(current.index) === indexKey(index)) await compare(index)
    },
    /**
     * Called with what the page shows of the index. Compares when the index was not compared yet, and again when the
     * page shows something the comparison does not know, because then this PC changed after it. One unknown thing
     * starts one comparison, so a comparison that cannot explain the page is not repeated without end.
     */
    show(index: IndexScope, shown: ShownThings) {
      const current = state.get()
      if (current.phase === "standalone") return
      if (current.phase === "idle" || indexKey(current.index) !== indexKey(index)) {
        asked = undefined
        void compare(index)
        return
      }
      if (current.phase !== "ready") return
      const unknown = unknownTo(current.comparison, shown)
      if (unknown === undefined) asked = undefined
      else if (unknown !== asked) {
        asked = unknown
        void compare(index)
      }
    },
  }
}
