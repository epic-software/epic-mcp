import { createCell } from "./cell.ts"
import type { IndexTransfer } from "./local-copy.ts"

/** What the last fetch of an index brought to this PC, kept for the Local indexes page that opens after it. */
export function createArrivals() {
  const state = createCell<IndexTransfer | undefined>(undefined)
  return {
    subscribe: state.subscribe,
    getSnapshot: state.get,
    set: (arrival: IndexTransfer) => state.set(arrival),
    dismiss: () => state.set(undefined),
  }
}

export type Arrivals = ReturnType<typeof createArrivals>
