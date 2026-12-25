import type { IndexScope } from "@epic/web-features/knowledge-index/navigation"
import type { NamedStorage } from "../index-storage.ts"
import { createCell } from "./cell.ts"
import type { FetchFlow } from "./fetch-flow.ts"
import type { IndexTransfer } from "./local-copy.ts"
import type { PublishFlow } from "./publish-flow.ts"

/** The dialog of a fetch or a publish, with everything it shows, so that another page can show it too. */
type RunDialog = { kind: "publish"; title: string; flow: PublishFlow }
  | { kind: "fetch" | "take-host"; title: string; description: string; workspaceName: string; flow: FetchFlow }

/** What a page of the indexes does for a run that ends. */
interface RunPage {
  /** Reads the index again, because a run may have changed what `changed` holds of it. */
  settled: (index: IndexScope, changed: NamedStorage) => void
  /** Opens the copy that a fetch made on this PC. */
  openCopy: (result: IndexTransfer) => void
}

/**
 * The one dialog of a fetch or a publish, kept outside the pages. A run that is on its way goes on when the person
 * leaves the page that started it, also when the pages of the other storage replace all of its pages. The page on
 * screen then shows the dialog, and the end of the run reaches that page.
 */
export function createOpenRun() {
  const state = createCell<{ dialog: RunDialog; owner: object; left: boolean } | undefined>(undefined)
  let page: RunPage | undefined
  // The run whose end may take the person to another page. One that they left behind takes them nowhere.
  let followed: RunDialog["flow"] | undefined

  return {
    subscribe: state.subscribe,
    /** The dialog that a page shows: the one it opened, and one that another page was left with. */
    dialogOf(owner: object): RunDialog | undefined {
      const open = state.get()
      return open && (open.owner === owner || open.left) ? open.dialog : undefined
    },
    /**
     * Says which page is on screen. A page that is hidden says nothing, so the last one stays: it is the page of the
     * run when the person went to another module, and it still has its state.
     */
    enter(next: RunPage) { page = next },
    /** Opens a dialog for a page, in place of any other one. */
    open(dialog: RunDialog, owner: object) {
      state.get()?.dialog.flow.cancel()
      followed = dialog.flow
      state.set({ dialog, owner, left: false })
    },
    /** The person closes the dialog. */
    close() {
      state.get()?.dialog.flow.cancel()
      followed = undefined
      state.set(undefined)
    },
    /** The person leaves the page. A run that has nothing on its way ends with its dialog. Another one keeps it, and tells there what it did. */
    leave() {
      const open = state.get()
      followed = undefined
      if (!open) return
      if (open.dialog.flow.cancel()) state.set(undefined)
      else if (!open.left) state.set({ ...open, left: true })
    },
    /** Tells the page on screen that a run ended that may have changed what `changed` holds of an index. */
    settled(index: IndexScope, changed: NamedStorage) { page?.settled(index, changed) },
    /** Opens the copy of a fetch that is done, for a person who stayed on its page. */
    fetched(flow: FetchFlow, result: IndexTransfer) { if (followed === flow) page?.openCopy(result) },
  }
}

export type OpenRunStore = ReturnType<typeof createOpenRun>
