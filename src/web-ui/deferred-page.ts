import { useState } from "react"

/** Hold the rendered page while its editor owns the screen. A completed edit keeps its mounted reader. */
export function useDeferredPage<T>(key: string, value: T, { hold, preserve = hold }: { hold: boolean; preserve?: boolean }) {
  const [shown, setShown] = useState({ key, value, visit: 0, held: false })
  if (key !== shown.key && !hold) {
    const next = { key, value, visit: shown.held ? shown.visit : shown.visit + 1, held: false }
    setShown(next)
    return next
  }
  const held = key !== shown.key && (shown.held || preserve)
  if (held !== shown.held) setShown({ ...shown, held })
  return shown
}
