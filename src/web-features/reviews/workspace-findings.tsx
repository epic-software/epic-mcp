import { useCallback, useEffect, useEffectEvent, useRef, useState, type ReactNode } from "react"
import { ArrowRight, ChevronRight, CloudUpload, LockKeyhole, RefreshCw } from "lucide-react"
import { Button } from "@epic/web-ui/components/button"
import { errorMessage, GatewayError } from "../errors.ts"
import { useHostCapabilities } from "../host.tsx"
import { LocalExcerpt, Projection, ReviewDrawer, stateLabel } from "./finding-parts.tsx"
import type { FindingAddress, FindingRecord, FindingsPage, ReviewGateway } from "./gateway.ts"

/** One finding of the workspace. It is plain data, so a shell can keep it in memory or in an address. */
export type FindingLocation = Pick<FindingAddress, "scanId" | "findingId">

export interface WorkspaceFindingsProps {
  /** Keep one object as long as its server and its reader stay the same. A new one starts with no findings. */
  gateway: ReviewGateway
  workspace: { id: string; name?: string }
  /** The finding whose sheet is open, for a shell that passes `openFinding`. Without it only the list shows. */
  finding?: FindingLocation
  /**
   * The person opened a finding, or closed it: then `to` is undefined. The shell answers by passing another `finding`. The view reads
   * it then, so its sheet opens with the answer. A finding that cannot be read leaves the list with the error, and the shell keeps its
   * place: Refresh and another click read it again. Without this the view keeps the open finding itself.
   */
  openFinding?(to?: FindingLocation): void
  /** What the shell puts beside Refresh, such as the way to its other pages of Reviews. */
  navigation?: ReactNode
  /** What the shell puts below the list. */
  footer?: ReactNode
}

const findingKey = ({ scanId, findingId }: FindingLocation) => scanId + "/" + findingId

/** A later page can repeat a finding that is already shown. The list keeps the row it shows and adds the others. */
function joined(shown: FindingsPage, later: FindingsPage): FindingsPage {
  const known = new Set(shown.items.map(findingKey))
  const added = later.items.filter(item => {
    const key = findingKey(item)
    if (known.has(key)) return false
    known.add(key)
    return true
  })
  return { items: [...shown.items, ...added], next: later.next }
}

/** Starts now, or when the person looks at the page. Returns what ends the wait. */
function whenVisible(start: () => void) {
  let started = false
  const look = () => {
    if (document.hidden || started) return
    started = true
    start()
  }
  look()
  document.addEventListener("visibilitychange", look)
  return () => document.removeEventListener("visibilitychange", look)
}

/** One read at a time. The answer of an earlier one never replaces what a later one shows. */
function useLatestRead() {
  const [busy, setBusy] = useState(false)
  const [error, setError] = useState("")
  const active = useRef<AbortController>(undefined)
  const run = useCallback(async (work: (signal: AbortSignal) => Promise<void>) => {
    active.current?.abort()
    const controller = new AbortController()
    active.current = controller
    setBusy(true)
    try {
      await work(controller.signal)
      return undefined
    } catch (failure) {
      if (controller.signal.aborted) return undefined
      setError(errorMessage(failure, "Check the connection and try again."))
      return failure
    } finally {
      if (active.current === controller) setBusy(false)
    }
  }, [])
  const stop = useCallback(() => active.current?.abort(), [])
  return { busy, error, setError, run, stop }
}

/** The findings that people approved for a workspace, with the record of one in a sheet. Nothing here writes, and nothing follows the server. */
export function WorkspaceFindings(props: WorkspaceFindingsProps) {
  return <FindingList key={props.workspace.id} {...props} />
}

function FindingList({ gateway, workspace: { id: workspaceId, name: workspace = "Workspace" }, finding, openFinding, navigation, footer }: WorkspaceFindingsProps) {
  const { unavailable, origin: origins } = useHostCapabilities()
  const absent = unavailable?.reviews
  const origin = origins?.reviews?.findings
  const [source, setSource] = useState(gateway)
  const [page, setPage] = useState<FindingsPage>()
  const [answer, setAnswer] = useState<{ of: string; record: FindingRecord }>()
  const [own, setOwn] = useState<FindingLocation>()
  const list = useLatestRead()
  const sheet = useLatestRead()
  const { run: readList, stop: stopList, setError: setListError } = list
  const { run: readSheet, stop: stopSheet, setError: setSheetError } = sheet
  // A shell that keeps the place says which finding is open. Otherwise the view does.
  const place = openFinding ? finding : own
  const placed = place && findingKey(place)
  const move = openFinding ?? setOwn
  /** Counts the times that the person asked again for the finding of the same place. */
  const [again, setAgain] = useState(0)
  const [seen, setSeen] = useState(placed)
  if (source !== gateway) {
    setSource(gateway)
    setPage(undefined)
    setAnswer(undefined)
    setOwn(undefined)
    setListError("")
    setSheetError("")
  }
  if (seen !== placed) {
    setSeen(placed)
    setAnswer(undefined)
    // A view that keeps its own place leaves it when the finding cannot be read. What went wrong stays on the list.
    if (placed || openFinding) setSheetError("")
  }
  const record = answer?.of === placed ? answer?.record : undefined
  const busy = list.busy || sheet.busy

  const load = useCallback(() => readList(async signal => {
    setPage(await gateway.findings({ workspaceId }, { signal }))
    setListError("")
  }), [gateway, readList, setListError, workspaceId])

  const served = !absent?.findings
  useEffect(() => {
    if (!served) return
    const end = whenVisible(() => void load())
    return () => {
      end()
      stopList()
    }
  }, [load, served, stopList])

  /** Starts again when a read failed because the reader became another one. Whether it did. */
  function anotherReader(failure: unknown) {
    if (!(failure instanceof GatewayError && failure.member === "account")) return false
    // What is shown belongs to another reader.
    setPage(undefined)
    setAnswer(undefined)
    setSheetError("")
    if (place) move(undefined)
    void load()
    return true
  }
  const open = useEffectEvent(async () => {
    if (!place) return
    const { scanId, findingId } = place
    const of = findingKey(place)
    const failure = await readSheet(async signal => {
      const record = await gateway.finding({ workspaceId, scanId, findingId }, { signal })
      setAnswer({ of, record })
    })
    if (failure && !anotherReader(failure)) setOwn(undefined)
  })
  // biome-ignore lint/correctness/useExhaustiveDependencies(again): Asking again reads the same finding again.
  // biome-ignore lint/correctness/useExhaustiveDependencies(gateway): The finding of another server or reader is another one.
  useEffect(() => {
    if (!served || !placed) return
    const end = whenVisible(() => void open())
    return () => {
      end()
      stopSheet()
    }
  }, [again, gateway, placed, served, stopSheet])

  function clear() {
    setListError("")
    setSheetError("")
  }
  async function more(shown: FindingsPage) {
    clear()
    anotherReader(await readList(async signal => setPage(joined(shown, await gateway.findings({ workspaceId, cursor: shown.next }, { signal })))))
  }
  function show(item: FindingLocation, row: HTMLElement) {
    if (busy) return
    clear()
    // Some browsers do not focus what is clicked. The sheet gives the focus back to what had it when it opened.
    row.focus({ preventScroll: true })
    if (findingKey(item) === placed) setAgain(count => count + 1)
    else move({ scanId: item.scanId, findingId: item.findingId })
  }
  async function older(of: string, shown: FindingRecord) {
    clear()
    const { scanId, findingId } = shown.finding
    anotherReader(await readSheet(async signal => {
      const { history, before } = await gateway.finding({ workspaceId, scanId, findingId, before: shown.before }, { signal })
      setAnswer({ of, record: { ...shown, before, history: [...history, ...shown.history] } })
    }))
  }
  function refresh() {
    clear()
    void load()
    if (placed && !record) setAgain(count => count + 1)
  }
  function close() {
    clear()
    move(undefined)
  }

  const alert = (error: string) => error && <div role="alert" ref={element => { if (record) element?.scrollIntoView({ block: "nearest" }) }}
    className="rounded-lg border border-destructive p-3 text-sm">{error}</div>
  const shown = page?.items ?? []
  return <div className="reviews-live"><div className="review-wrap">
    <div className="review-nav row between">
      <div className="row tabs">{navigation}</div>
      {served && <div className="row actions">
        <Button disabled={busy} aria-label="Refresh" title="Refresh" variant="outline" size="icon" onClick={refresh}><RefreshCw /></Button>
      </div>}
    </div>
    <section className="space-y-4">
      {!record && alert(sheet.error || list.error)}
      <h1>Workspace findings</h1>
      <p className="meta">Only approved findings are visible here. Most recent activity first.</p>
      {served && origin && <p className="meta">{origin}</p>}
      {(!served || page || !list.error) && <div className="queue-list">
        {!served && <p className="empty-queue">{absent?.findings}</p>}
        {served && !page && <p role="status" className="empty-queue">Loading workspace findings…</p>}
        {page && !shown.length && <div className="empty-queue"><LockKeyhole className="mx-auto mb-4" />No Findings have been promoted to this workspace.</div>}
        {shown.map(item =>
          // A disabled row would lose the focus while its finding is read, and nothing would give it back.
          <button type="button" aria-disabled={busy} key={findingKey(item)} className="drow entry" onClick={event => show(item, event.currentTarget)}>
            <span className="observation"><strong>{item.title}</strong><small>{item.location}</small></span>
            <span className="pill confirmed"><CloudUpload size={14} />{stateLabel(item.state)}</span>
            <span className="checkline">{item.author || "Workspace member"} · {new Date(item.updatedAt).toLocaleString()}</span><ChevronRight className="chev" size={16} />
          </button>)}
      </div>}
      {page && shown.length > 0 && <div className="flex items-center justify-between gap-3">
        <small role="status">{shown.length} {shown.length === 1 ? "finding" : "findings"} shown</small>
        {page.next !== null && <Button variant="outline" disabled={busy} onClick={() => void more(page)}>Load more findings</Button>}
      </div>}
    </section>
    {footer}
  </div>
    <ReviewDrawer title={record && "Workspace Finding"} description={workspace + " · Workspace findings"} busy={busy} dismiss={close}>
      {alert(sheet.error)}
      {record && placed && <>
        {origin && <p className="notice">{origin}</p>}
        <Projection own={record.own} finding={record.finding} history={record.history} begun={record.before === null} workspace={workspace} publishedAt={record.publishedAt}
          excerpt={absent?.excerpt ? <p className="code-note">{absent.excerpt}</p> : gateway.excerpt &&
            <LocalExcerpt showLocation={false} key={findingKey(record.finding)} gateway={gateway} workspaceId={workspaceId} finding={record.finding} />} />
        {record.before !== null && <Button disabled={busy} variant="outline" onClick={() => void older(placed, record)}>Load older history</Button>}
        <Button variant="outline" disabled={busy} onClick={close}>Workspace findings <ArrowRight /></Button>
      </>}
    </ReviewDrawer>
  </div>
}
