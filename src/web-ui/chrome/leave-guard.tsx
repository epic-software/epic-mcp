import { createContext, useContext, useLayoutEffect, type MouseEvent } from "react"

export const DraftInteractionLocked = createContext(false)
export const PageNavigation = createContext<((href: string) => void) | undefined>(undefined)

export function DraftGuard({ label, dirty }: { label: string; dirty: boolean }) {
  // Activity keeps hidden view DOM mounted. A draft removed from a page leaves no guard behind.
  return dirty ? <span hidden data-epic-draft={label} /> : null
}

export function activeDrafts(root: ParentNode = document) {
  return [...new Set(Array.from(root.querySelectorAll<HTMLElement>("[data-epic-draft]"),
    element => element.dataset.epicDraft ?? "").filter(Boolean))]
}

export function followPage(navigate: ((href: string) => void) | undefined, href: string) {
  return (event: MouseEvent<HTMLAnchorElement>) => {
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
