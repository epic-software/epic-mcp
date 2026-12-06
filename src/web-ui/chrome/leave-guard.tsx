import { createContext } from "react"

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
