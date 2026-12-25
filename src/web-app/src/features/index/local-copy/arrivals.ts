import { indexKey } from "@epic/web-features/knowledge-index/navigation"
import { createCell } from "./cell.ts"
import type { IndexTransfer } from "./local-copy.ts"

/** What the last fetch of an index brought to this PC, kept for the Local indexes page that opens after it. */
export function createArrivals() {
  const state = createCell<IndexTransfer | undefined>(undefined)
  let read: IndexTransfer | undefined
  return {
    subscribe: state.subscribe,
    getSnapshot: state.get,
    set(arrival: IndexTransfer) {
      read = undefined
      state.set(arrival)
    },
    dismiss: () => state.set(undefined),
    /** Says which index page of this PC is on screen, if any. What a fetch brought is gone once its page was shown and another one is. */
    visit(shown: string | undefined) {
      const arrival = state.get()
      if (!arrival) return
      if (indexKey(arrival.index) === shown) read = arrival
      else if (read === arrival) state.set(undefined)
    },
  }
}

export type Arrivals = ReturnType<typeof createArrivals>
