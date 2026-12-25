import { useEffectEvent, useLayoutEffect, useRef, useState, type FormEvent } from "react"
import { ArrowLeft, X } from "lucide-react"
import { useReportedDraft } from "@epic/web-ui/chrome/leave-guard"
import { Button } from "@epic/web-ui/components/button"
import { Sheet, SheetContent, SheetDescription, SheetHeader, SheetTitle } from "@epic/web-ui/components/sheet"
import { useOpenItems, useWrites } from "../host.tsx"
import { errorMessage } from "../errors.ts"
import { afterSave, Editor, prepare } from "./editor.tsx"
import { refused, type Mutation, type View } from "./payloads.ts"
import { Details } from "./details.tsx"
import { tabs, writeOf, type BacklogRecord, type Panel, type Tab } from "./rows.ts"

const titles = { gate: "gate", requirement: "requirement", item: "work item", evidence: "evidence", test: "acceptance test", milestone: "milestone",
  mapping: "gate mapping", scenario: "business scenario", baseline: "baseline", decision: "decision" }

type Props = {
  /** The open record of the location, or else the editor of a new one. */
  record?: BacklogRecord; draft?: Panel; openRecord: (record: BacklogRecord) => void
  data: View; destination: string; pending: boolean; close: () => void
  /** Whether a repeat of a wording edit starts with a read, as saveMutation does for a gateway without idempotent requirement saves. */
  readsWordingFirst: boolean
  save: (edit: Mutation, retry: boolean) => Promise<void>; saved: (kind: Tab) => void
}

type Position = { panel: Panel; offset: number; expanded: boolean[]; link?: string }

export function PlanningSheet({ record, draft, openRecord, destination, close, ...props }: Props) {
  const [first] = useState<Panel>(() => record ?? draft!)
  const [panel, setPanel] = useState(first)
  // A refresh may finish after the sheet opens, as the one after a save. A record takes its values. An editor keeps the values and
  // the version that the person reviewed together.
  const [data, setData] = useState(props.data)
  if (!panel.edit && data !== props.data) setData(props.data)
  const allowed = useWrites("backlog")(writeOf(panel.kind))
  const [trail, setTrail] = useState<Position[]>([])
  const restore = useRef<Position | undefined>(undefined)
  const opener = useRef<HTMLElement | null>(null)
  const body = useRef<HTMLElement>(null)
  const closeButton = useRef<HTMLButtonElement>(null)
  const [busy, setBusy] = useState(false)
  const [dirty, setDirty] = useState(false)
  const [discard, setDiscard] = useState<"back" | "close">()
  const [error, setError] = useState("")
  const [uncertain, setUncertain] = useState<Mutation>()
  const checkingWording = props.readsWordingFirst && uncertain && "requirement" in uncertain && !!uncertain.requirement.expectedVersion
  useReportedDraft("Backlog", dirty || busy || !!uncertain)
  useOpenItems("detail", panel.id ? { items: [{ kind: panel.kind, ids: { id: panel.id } }] } : undefined)
  const title = titles[panel.kind]
  const prefix = panel.edit ? panel.id ? "Edit " : panel.kind === "decision" || panel.kind === "evidence" ? "Record " : "New " : ""
  function position(): Position {
    const active = document.activeElement
    const expanded = Array.from(body.current?.querySelectorAll("details") ?? [], detail => detail.open)
    return { panel, expanded, offset: body.current?.scrollTop ?? 0, link: active instanceof HTMLElement ? active.dataset.backlogLink : undefined }
  }
  function open(next: Panel) {
    if (next.edit) {
      setTrail([...trail, position()])
      setPanel(next)
    } else if (next.id) openRecord({ kind: next.kind as Tab, id: next.id })
  }
  function endDraft() {
    setDirty(false)
    setDiscard(undefined)
    setError("")
    setUncertain(undefined)
  }

  // The location decides which record is open. It also moves without a click here, as when a person goes back or forward.
  const follow = useEffectEvent((next: BacklogRecord) => {
    const shown = panel.edit ? trail.at(-1)?.panel : panel
    if (shown?.kind === next.kind && shown.id === next.id) return
    // The sheet still shows the record that is left, so its place can be kept. An editor is not a place to return to.
    const passed = panel.edit ? trail : [...trail, position()]
    const existing = passed.findIndex(entry => entry.panel.kind === next.kind && entry.panel.id === next.id)
    restore.current = passed[existing]
    setTrail(existing >= 0 ? passed.slice(0, existing) : passed)
    setPanel(next)
    endDraft()
  })
  const { kind: recordKind, id: recordId } = record ?? {}
  useLayoutEffect(() => { if (recordKind && recordId) follow({ kind: recordKind, id: recordId }) }, [recordKind, recordId])

  // Related records share a sheet. Back must take the reader to the same link in a long list.
  useLayoutEffect(() => {
    const area = body.current
    if (!area || (panel === first && !restore.current)) return
    const previous = restore.current
    restore.current = undefined
    const link = previous?.link ? area.querySelector<HTMLElement>('[data-backlog-link="' + CSS.escape(previous.link) + '"]') : null
    if (previous) area.querySelectorAll("details").forEach((detail, i) => { detail.open = previous.expanded[i] ?? false })
    area.scrollTop = previous?.offset ?? 0
    const target = link || closeButton.current
    target?.focus({ preventScroll: true })
    if (link) {
      const bounds = area.getBoundingClientRect()
      const rect = link.getBoundingClientRect()
      if (rect.bottom <= bounds.top || rect.top >= bounds.bottom) link.scrollIntoView({ block: "nearest" })
    }
  }, [panel, first])

  function leave(direction: "back" | "close") {
    const previous = direction === "back" && trail.at(-1)
    if (!previous) return close()
    if (!panel.edit) return open(previous.panel)
    setTrail(trail.slice(0, -1))
    restore.current = previous
    setPanel(previous.panel)
    endDraft()
  }

  function requestClose(direction: "back" | "close") {
    if (busy) return
    if (dirty || uncertain) setDiscard(direction)
    else leave(direction)
  }
  async function submit(event: FormEvent<HTMLFormElement>) {
    event.preventDefault()
    if (busy || props.pending || !allowed) return
    setError("")
    let request: Mutation | undefined
    try {
      request = uncertain ?? prepare(new FormData(event.currentTarget), panel, data)
      setBusy(true)
      await props.save(request, !!uncertain)
      props.saved(afterSave(panel))
    } catch (failure) {
      // The refusal of a repeat is unknown too, so an uncertain edit stays uncertain until it is confirmed.
      if (request && !refused(failure)) setUncertain(request)
      setError(errorMessage(failure, "The save could not be confirmed."))
    } finally { setBusy(false) }
  }
  const group = panel.edit ? prefix + title : tabs[panel.kind as Tab]
  return <Sheet open onOpenChange={value => { if (!value) requestClose("close") }}>
    <SheetContent side="right" showCloseButton={false}
      className="backlog-sheet h-dvh w-full gap-0 overflow-hidden bg-card shadow-2xl sm:w-4/5 sm:max-w-[calc(25%_+_32rem)] motion-reduce:animate-none"
      onOpenAutoFocus={event => {
        if (document.activeElement instanceof HTMLElement) opener.current = document.activeElement
        event.preventDefault()
        closeButton.current?.focus({ preventScroll: true })
      }}
      onCloseAutoFocus={event => {
        if (opener.current?.isConnected) {
          event.preventDefault()
          opener.current.focus({ preventScroll: true })
        }
      }}
      onInteractOutside={event => { if (panel.edit) event.preventDefault() }}>
      <SheetHeader className="shrink-0 flex-row items-center gap-3 border-b px-3 py-2.5 sm:px-[22px] sm:py-3">
        {trail.length > 0 && <Button type="button" size="sm" variant="ghost" disabled={busy} onClick={() => requestClose("back")}>
          <ArrowLeft aria-hidden />Back
        </Button>}
        <SheetTitle className="min-w-0 text-sm leading-normal text-muted-foreground">{group}</SheetTitle>
        <SheetDescription className="min-w-0 flex-1 truncate text-right text-xs max-sm:sr-only">{destination}</SheetDescription>
        <Button ref={closeButton} type="button" className="ml-auto shrink-0" variant="ghost" size="icon" aria-label="Close details"
          disabled={busy} onClick={() => requestClose("close")}><X aria-hidden /></Button>
      </SheetHeader>
      {panel.edit ? <form key={panel.kind} onSubmit={submit} onChange={() => { setDirty(true); setDiscard(undefined) }}
        className="flex min-h-0 flex-1 flex-col wrap-anywhere">
        <section ref={body} className="min-h-0 flex-1 overflow-y-auto overscroll-contain p-5 sm:px-7 sm:py-6">
          <h2>{prefix}{title}{panel.id && " · " + panel.id}</h2>
          <p className="mt-2 mb-6 text-sm text-muted-foreground">{destination} · Required fields are marked *</p>
          <fieldset disabled={busy || !!uncertain} className="min-w-0 space-y-4">
            <Editor panel={panel} data={data} />
          </fieldset>
        </section>
        <div className="max-h-[45dvh] shrink-0 space-y-3 overflow-y-auto border-t px-5 py-4 sm:px-7">
          {!allowed && <p role="status" className="text-sm">You can no longer save here. Copy what you need before you close.</p>}
          {error && <p role="alert" className="text-sm text-destructive">{error}</p>}
          {uncertain && <p className="text-sm">{checkingWording
            ? "We’ll check the current wording before retrying this edit."
            : "The save may have succeeded. Retry the same request or close and refresh before creating another edit."}</p>}
          {discard ? <div className="flex flex-wrap items-center justify-end gap-2">
            <span className="mr-auto text-sm">Discard this draft?</span>
            <Button type="button" variant="outline" onClick={() => setDiscard(undefined)}>Keep editing</Button>
            <Button type="button" variant="destructive" onClick={() => leave(discard)}>Discard draft</Button>
          </div> : <div className="flex flex-wrap justify-end gap-2">
            <Button type="button" variant="outline" onClick={() => requestClose(trail.length ? "back" : "close")} disabled={busy}>Cancel</Button>
            <Button variant="contrast" type="submit" disabled={busy || props.pending || !allowed}>{busy ? "Saving…" : checkingWording ? "Check and retry" : uncertain ? "Retry same request" : "Save " + title}</Button>
          </div>}
        </div>
      </form> : <section ref={body} aria-label="Record details"
        className="min-h-0 flex-1 overflow-y-auto overscroll-contain p-5 wrap-anywhere outline-offset-[-4px] sm:px-7 sm:pt-[25px] sm:pb-[34px]">
        <Details key={panel.kind + panel.id} panel={panel} data={data} open={open} />
      </section>}
    </SheetContent>
  </Sheet>
}
