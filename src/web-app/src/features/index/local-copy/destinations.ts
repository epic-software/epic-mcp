import { indexHref } from "../routes.ts"
import type { IndexScope } from "@epic/web-features/knowledge-index/navigation"
import type { IndexStorage } from "../index-storage.ts"

/**
 * The index pages that the person had on screen, and the ones that the app opens for them in the other place of an
 * index: the local copy after a fetch, and the index on the host from the page of its copy. Such a page can belong to a
 * workspace that is not the selected one, and Back can lead to it from the other storage. The pages of a storage then
 * open in the workspace kept here. Any other address, such as one of a launch, does not change the workspace, and
 * neither does an address from before the person chose another workspace.
 */
export function createDestinations() {
  const opened = new Map<string, string>()
  return {
    /** Remembers the page of an index in a storage, when it is shown and when the person is about to open it. */
    open(index: IndexScope, storage?: IndexStorage) {
      const { workspaceId, shortKey } = index
      opened.set(indexHref({ view: "index", workspaceId, shortKey }, storage), workspaceId)
    },
    /** The person chose another workspace. The pages from before that choice belong to it no longer. */
    forget: () => opened.clear(),
    /** The workspace to show for an address: that of an opened page, also for the sources and the documents below it. */
    workspaceOf(hash: string): string | undefined {
      return [...opened].find(([address]) => hash === address || hash.startsWith(address + "/"))?.[1]
    },
  }
}

export type Destinations = ReturnType<typeof createDestinations>
