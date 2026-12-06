export type DraftBoundary = "page" | "workspace"

/** A view holds draft registrations and one cancellation lifetime for the current page. */
export function createViewDrafts(isVisible: () => boolean) {
  const drafts = new Map<symbol, { label: string; boundary: DraftBoundary }>()
  let page = new AbortController()
  let workspace = new AbortController()

  return {
    signalFor: (boundary: DraftBoundary) => (boundary === "page" ? page : workspace).signal,
    isVisible,
    update(id: symbol, label: string, boundary: DraftBoundary, dirty: boolean, signal: AbortSignal) {
      if (signal.aborted) return
      if (dirty) drafts.set(id, { label, boundary })
      else drafts.delete(id)
    },
    labels(boundary: DraftBoundary) {
      return [...new Set([...drafts.values()]
        .filter(draft => boundary === "workspace" || draft.boundary === "page")
        .map(draft => draft.label))]
    },
    discard(boundary: DraftBoundary) {
      page.abort()
      page = new AbortController()
      if (boundary === "workspace") {
        workspace.abort()
        workspace = new AbortController()
      }
      for (const [id, draft] of drafts) {
        if (boundary === "workspace" || draft.boundary === "page") drafts.delete(id)
      }
    },
  }
}

export type ViewDrafts = ReturnType<typeof createViewDrafts>
