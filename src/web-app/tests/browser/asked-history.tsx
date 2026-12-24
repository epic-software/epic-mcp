import { useEffect, useRef, useState } from "react"
import { Button } from "@epic/web-ui/components/button"
import { Dialog, DialogContent, DialogDescription, DialogFooter, DialogHeader, DialogTitle } from "@epic/web-ui/components/dialog"
import { usePageDrafts } from "@epic/web-ui/page-drafts"
import type { Scope } from "@epic/web-ui/scope"

/** The place of the current entry in the history, so the shell can tell how far Back or Forward went. */
const entry = () => (window.history.state as { entry?: number } | null)?.entry ?? 0

/** What a shell with addresses does around a shared view: the address names the location, and Back asks about open drafts first. */
export function useAskedHistory<Location>(workspace: Scope, read: () => Location, write: (query: URLSearchParams, to: Location) => void) {
  const [place, setPlace] = useState(read)
  const { view, open, discard, revision } = usePageDrafts(workspace)
  const at = useRef(entry())
  const [asked, setAsked] = useState<{ steps: number; labels: readonly string[] }>()
  useEffect(() => {
    // The browser moves first and tells afterwards. With an open draft the shell goes back to the entry of the view and asks.
    function follow() {
      const steps = entry() - at.current
      if (steps === 0) return
      const drafts = open()
      if (drafts.length) {
        setAsked({ steps, labels: drafts.map(({ label }) => label) })
        window.history.go(-steps)
        return
      }
      at.current = entry()
      setPlace(read())
    }
    window.addEventListener("popstate", follow)
    return () => window.removeEventListener("popstate", follow)
  }, [open, read])

  function go(to: Location, replace = false) {
    const url = new URL(window.location.href)
    write(url.searchParams, to)
    if (replace) window.history.replaceState({ entry: at.current }, "", url)
    else window.history.pushState({ entry: ++at.current }, "", url)
    setPlace(to)
  }

  const question = <Dialog open={asked !== undefined} onOpenChange={open => { if (!open) setAsked(undefined) }}>
    <DialogContent>
      <DialogHeader>
        <DialogTitle>Discard drafts?</DialogTitle>
        <DialogDescription>Leaving this page discards the open draft in {asked?.labels.join(", ")}.</DialogDescription>
      </DialogHeader>
      <DialogFooter>
        <Button variant="outline" onClick={() => setAsked(undefined)}>Keep drafts</Button>
        <Button variant="destructive" onClick={() => {
          setAsked(undefined)
          discard()
          if (asked) window.history.go(asked.steps)
        }}>Discard drafts</Button>
      </DialogFooter>
    </DialogContent>
  </Dialog>
  return { place, go, drafts: view, revision, question }
}
