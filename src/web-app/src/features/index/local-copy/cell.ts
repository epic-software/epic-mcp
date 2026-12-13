type Listener = () => void

/**
 * A value with listeners. The comparison of a page and the runs of its two actions keep their state in one, outside
 * React, so a run that is under way keeps its place when the page renders again, and a test drives it without a page.
 */
export function createCell<T>(initial: T) {
  let value = initial
  const listeners = new Set<Listener>()
  return {
    get: () => value,
    set(next: T) {
      value = next
      for (const listener of [...listeners]) listener()
    },
    subscribe(listener: Listener) {
      listeners.add(listener)
      return () => { listeners.delete(listener) }
    },
  }
}
