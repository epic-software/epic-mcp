import { useCallback, useLayoutEffect, useMemo, useRef, useState } from "react"
import type { ViewDrafts } from "./chrome/leave-guard.tsx"
import { createScope, type OpenDraft, type Scope } from "./scope.ts"

/** What a shell asks a view before it goes to another place, and what it tells the view once the person gave the input up. */
export interface PageDrafts {
  /** The value for `Drafts.Provider` of "@epic/web-ui/chrome/leave-guard" around the view. */
  readonly view: ViewDrafts
  /**
   * The unsaved input of the view at the moment of the call: a changed form, a save on its way and a save whose outcome is
   * unknown. It is empty when the shell may leave. It needs no render, so a handler of the history can call it.
   */
  open(): readonly OpenDraft[]
  /** The person gave the input up. Call it from an event handler, before the shell passes the new location. */
  discard(): void
  /** Changes with every discard. As the key of the view it drops the forms that were given up. */
  readonly revision: number
}

/**
 * Lets a shell with an address ask before it accepts Back, Forward or a link. As long as the shell passes the old location, the
 * view keeps its input, and also the request that a repeat of an uncertain save sends again. `workspace` is the scope of the workspace.
 */
export function usePageDrafts(workspace: Scope): PageDrafts {
  const [current, setCurrent] = useState(() => ({ workspace, page: createScope(workspace), revision: 0 }))
  if (current.workspace !== workspace) setCurrent({ workspace, page: createScope(workspace), revision: current.revision + 1 })
  const latest = useRef(current)
  useLayoutEffect(() => { latest.current = current }, [current])
  const open = useCallback(() => latest.current.page.drafts.dirty(), [])
  const discard = useCallback(() => {
    const { workspace, page, revision } = latest.current
    page.end()
    latest.current = { workspace, page: createScope(workspace), revision: revision + 1 }
    setCurrent(latest.current)
  }, [])
  const view = useMemo<ViewDrafts>(() => ({ page: current.page, workspace: current.workspace, visible: () => true }), [current])
  return { view, open, discard, revision: current.revision }
}
