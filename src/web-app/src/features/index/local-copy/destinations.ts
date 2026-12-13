import { indexHref } from "../routes.ts"
import type { IndexScope, IndexStorage } from "../index-navigation.ts"

/**
 * The index pages that the person opened in the other place of an index: the local copy after a fetch, and the index on
 * the host from the page of its copy. Such a page can belong to a workspace that is not the selected one, so the page
 * opens in the workspace kept here. An address that is not here, from the history or from a launch, does not change the
 * workspace.
 */
export function createDestinations() {
  const opened = new Map<string, string>()
  return {
    /** Remembers that the person opens the page of an index in a storage. */
    open(index: IndexScope, storage?: IndexStorage) {
      const { workspaceId, shortKey } = index
      opened.set(indexHref({ view: "index", workspaceId, shortKey }, storage), workspaceId)
    },
    /** The workspace to show for an address: that of an opened page, also for the sources and the documents below it. */
    workspaceOf(hash: string): string | undefined {
      return [...opened].find(([address]) => hash === address || hash.startsWith(address + "/"))?.[1]
    },
  }
}

export type Destinations = ReturnType<typeof createDestinations>
