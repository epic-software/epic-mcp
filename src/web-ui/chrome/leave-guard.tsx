import { createContext, useCallback, useContext, useLayoutEffect, useRef, useState, type MouseEvent } from "react"

import type { DraftBoundary, ViewDrafts } from "./drafts.ts"

export const Drafts = createContext<ViewDrafts | undefined>(undefined)
export const DraftInteractionLocked = createContext(false)
export const PageNavigation = createContext<((href: string) => void) | undefined>(undefined)

export function useDraft(label: string, dirty: boolean, boundary: DraftBoundary = "page") {
  const drafts = useContext(Drafts)
  const [id] = useState(() => Symbol(label))
  const signal = drafts?.signalFor(boundary)
  const setDirty = useCallback((value: boolean) => {
    if (signal) drafts?.update(id, label, boundary, value, signal)
  }, [boundary, drafts, id, label, signal])
  useLayoutEffect(() => { setDirty(dirty) }, [dirty, setDirty])
  const registration = useRef(0)
  useLayoutEffect(() => {
    const current = ++registration.current
    return () => queueMicrotask(() => {
      // Activity disconnects child effects before the shell records which view is now visible.
      if (registration.current === current && drafts?.isVisible()) setDirty(false)
    })
  }, [drafts, setDirty])
  return setDirty
}

export function useDraftSignal() {
  return useContext(Drafts)?.signalFor("page")
}

export function DraftMarker({ label, dirty }: { label: string; dirty: boolean }) {
  return dirty ? <span hidden data-epic-draft={label} /> : null
}

export function DraftGuard({ label, dirty, boundary }: { label: string; dirty: boolean; boundary?: DraftBoundary }) {
  useDraft(label, dirty, boundary)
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
