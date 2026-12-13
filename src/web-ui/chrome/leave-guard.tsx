import { createContext, useCallback, useContext, useId, useLayoutEffect, useRef, type MouseEvent } from "react"

import type { Scope } from "../scope.ts"

type DraftBoundary = "page" | "workspace"

/** What a view offers the sites that still report a draft from component state. A site that holds its draft in a scope needs none of it. */
export interface ViewDrafts {
  /** Ends when a page discard or a workspace change discards the page this view shows. */
  page: Scope
  workspace: Scope
  visible: () => boolean
}

export const Drafts = createContext<ViewDrafts | undefined>(undefined)
export const DraftInteractionLocked = createContext(false)
export const PageNavigation = createContext<((href: string) => void) | undefined>(undefined)

/**
 * Reports a draft that still lives in component state: the scope lists it, the component holds it.
 * The scope cannot keep such a draft through an unmount. A site that moves to `useDraft` of "@epic/web-ui/scope" stops reporting.
 * The scope cannot clear it either: a discard by key leaves it listed. It ends with its scope, or when its component reports no draft.
 */
export function useReportedDraft(label: string, dirty: boolean, boundary: DraftBoundary = "page") {
  const view = useContext(Drafts)
  const scope = view?.[boundary]
  const key = `reported:${useId()}`
  const release = useRef<() => void>(undefined)
  const setDirty = useCallback((value: boolean) => {
    // A caller may keep this function across a discard. The scope it reported to has ended by then.
    if (!scope || scope.signal.aborted) return
    release.current?.()
    release.current = value ? scope.drafts.adopt(key, { label, dirty: () => true, clear() {} }) : undefined
  }, [key, label, scope])
  useLayoutEffect(() => { setDirty(dirty) }, [dirty, setDirty])
  const registration = useRef(0)
  useLayoutEffect(() => {
    const current = ++registration.current
    return () => queueMicrotask(() => {
      // Activity disconnects child effects before the shell records which view is now visible.
      if (registration.current === current && view?.visible()) setDirty(false)
    })
  }, [view, setDirty])
  return setDirty
}

export function useDraftSignal() {
  return useContext(Drafts)?.page.signal
}

/**
 * Says whether the view of the caller is on screen. A view that the person left for another module keeps its state and
 * still gets its answers. Such an answer must not change the address, because the address is of the module on screen.
 */
export function useViewOnScreen() {
  const view = useContext(Drafts)
  return useCallback(() => view?.visible() ?? true, [view])
}

export function DraftMarker({ label, dirty }: { label: string; dirty: boolean }) {
  return dirty ? <span hidden data-epic-draft={label} /> : null
}

export function DraftGuard({ label, dirty, boundary }: { label: string; dirty: boolean; boundary?: DraftBoundary }) {
  useReportedDraft(label, dirty, boundary)
  return <DraftMarker label={label} dirty={dirty} />
}

export function followPage(navigate: ((href: string) => void) | undefined, href: string) {
  return (event: MouseEvent<HTMLElement>) => {
    if (!navigate || event.defaultPrevented || event.button !== 0 || event.metaKey || event.ctrlKey || event.shiftKey || event.altKey) return
    event.preventDefault()
    navigate(href)
  }
}

export const PageHome = createContext<((open: (() => void) | undefined) => void) | undefined>(undefined)

export function usePageHome(open: (() => void) | undefined) {
  const register = useContext(PageHome)
  useLayoutEffect(() => {
    if (!open || !register) return
    register(open)
    return () => register(undefined)
  }, [open, register])
}
