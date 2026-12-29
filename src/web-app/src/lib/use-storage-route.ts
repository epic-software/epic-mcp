import { useLayoutEffect, useRef, useState } from "react"
import { hashHistoryPosition, revisitHash } from "@epic/web-ui/router"
import type { PageContext } from "../contracts/epic-module.ts"

/**
 * Each storage has its own workspaces, selection and drafts, so the scope starts again when the pages show another storage.
 * The address names the storage to show, and a page link to the other storage asks before it discards a draft. Back and
 * Forward bring such an address without a link. The scope then keeps the storage it shows and asks the same question
 * through the page guard: without a draft the pages follow the address at once. While the person decides, the browser
 * revisits the draft's original entry. If the person discards, it revisits the requested entry, leaving Back and
 * Forward available in their original order.
 */
export function useStorageRoute<T>(context: PageContext, hash: string, named: T) {
  const [shown, setShown] = useState(() => ({ storage: named, hash, position: hashHistoryPosition() }))
  const position = context.active ? hashHistoryPosition() : shown.position
  if (named === shown.storage && (hash !== shown.hash || position !== shown.position)) {
    setShown({ storage: named, hash, position })
  }
  const returning = useRef<{ restored: boolean; resume?: () => void }>(undefined)
  const leavePage = useRef(context.leavePage)
  useLayoutEffect(() => { leavePage.current = context.leavePage })
  useLayoutEffect(() => {
    if (!context.active) return
    if (named === shown.storage) {
      const traversal = returning.current
      if (traversal) {
        returning.current = undefined
        traversal.restored = true
        traversal.resume?.()
      }
      return
    }

    let released = false
    let traversal: typeof returning.current
    leavePage.current(() => {
      released = true
      if (!traversal) setShown({ storage: named, hash, position })
      else if (traversal.restored) revisitHash(hash, position)
      // The person can confirm before the browser finishes restoring the draft's entry.
      else traversal.resume = () => revisitHash(hash, position)
    }, shown.hash)
    if (!released) {
      traversal = { restored: false }
      returning.current = traversal
      revisitHash(shown.hash, shown.position)
    }
  }, [context.active, named, hash, position, shown.storage, shown.hash, shown.position])
  return shown
}
