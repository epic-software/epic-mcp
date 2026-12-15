/**
 * Decides when the pages may re-read a storage in the background and whether the answer of such a re-read may still
 * be shown. A read that the person starts, or that a navigation starts, makes every background answer from before it
 * stale when the two read the same thing. Background re-reads keep a minimum gap, whatever starts them, after the last
 * read of everything that a re-read reads: the last re-read or the last Refresh. Other reads do not move the gap, so a
 * person who keeps moving between pages still gets the re-reads.
 */
export function createLiveReads({ now = Date.now, gap = 30_000 }: { now?: () => number; gap?: number } = {}) {
  let generation = 0
  // The pages read when they open, so the first re-read waits a gap too.
  let last = now()
  return {
    /** A read in the foreground starts of something a re-read reads too. A background answer from before it is not shown. */
    foreground() {
      generation++
    },
    /** A Refresh starts, which reads all that a re-read would. A background answer from before it is not shown, and the next re-read waits a gap. */
    refreshed() {
      generation++
      last = now()
    },
    /** The generation of a background re-read that may start now, or undefined when the last one was too recent. */
    begin(): number | undefined {
      const time = now()
      if (time - last < gap) return undefined
      last = time
      return ++generation
    },
    /** True while no other read started after the background re-read of this generation. */
    latest(started: number) {
      return started === generation
    },
  }
}

/**
 * The most indexes whose dossier lists a background re-read reads again. A re-read costs the catalog and one list per
 * index, and the host allows a person a limited number of requests a minute for all their use of Epic.
 */
const maxLiveLists = 20

/**
 * The indexes whose dossier lists a background re-read reads. With at most `maxLiveLists` indexes shown, all of them.
 * Beyond that only indexes whose list was never asked for, such as one the re-read found, and at most `maxLiveLists` of
 * those; a list that is shown or that failed is not read again in the background, as a failed one has its own retry.
 */
export function liveListTargets<T>(indexes: readonly T[], stateOf: (index: T) => string | undefined): T[] {
  return indexes.length <= maxLiveLists ? [...indexes]
    : indexes.filter(index => stateOf(index) === undefined).slice(0, maxLiveLists)
}

/** Runs the task of each item with at most `limit` of them running at once, and settles when all have settled. */
export async function inBatches<T>(items: readonly T[], limit: number, run: (item: T) => Promise<unknown>) {
  let next = 0
  async function worker() {
    while (next < items.length) {
      const item = items[next++]
      await run(item).catch(() => undefined)
    }
  }
  await Promise.all(Array.from({ length: Math.min(limit, items.length) }, worker))
}
