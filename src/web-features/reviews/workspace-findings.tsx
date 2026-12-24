import { useCallback, useEffect, useRef, useState, type ReactNode } from "react"
import { ArrowRight, ChevronRight, CloudUpload, LockKeyhole, RefreshCw } from "lucide-react"
import { Button } from "@epic/web-ui/components/button"
import { errorMessage, GatewayError } from "../errors.ts"
import { useHostCapabilities } from "../host.tsx"
import { LocalExcerpt, Projection, ReviewDrawer, stateLabel } from "./finding-parts.tsx"
import type { FindingAddress, FindingRecord, FindingsPage, ReviewGateway } from "./gateway.ts"

export interface WorkspaceFindingsProps {
  /** Keep one object as long as its server and its reader stay the same. A new one starts with no findings. */
  gateway: ReviewGateway
  workspace: { id: string; name?: string }
  /** What the shell puts beside Refresh, such as the way to its other pages of Reviews. */
  navigation?: ReactNode
  /** What the shell puts below the list. */
  footer?: ReactNode
}

const findingKey = ({ scanId, findingId }: Pick<FindingAddress, "scanId" | "findingId">) => scanId + "/" + findingId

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

/** The findings that people approved for a workspace, with the record of one in a sheet. Nothing here writes, and nothing follows the server. */
export function WorkspaceFindings(props: WorkspaceFindingsProps) {
  return <FindingList key={props.workspace.id} {...props} />
}

function FindingList({ gateway, workspace: { id: workspaceId, name: workspace = "Workspace" }, navigation, footer }: WorkspaceFindingsProps) {
  const { unavailable, origin: origins } = useHostCapabilities()
  const absent = unavailable?.reviews
  const origin = origins?.reviews?.findings
  const [source, setSource] = useState(gateway)
  const [page, setPage] = useState<FindingsPage>()
  const [record, setRecord] = useState<FindingRecord>()
  const [busy, setBusy] = useState(false)
  const [error, setError] = useState("")
  const active = useRef<AbortController>(undefined)
  const loaded = useRef(false)
  if (source !== gateway) {
    setSource(gateway)
    setPage(undefined)
    setRecord(undefined)
    setError("")
  }

  /** One read at a time. The answer of an earlier one never replaces what a later one shows. */
  const read = useCallback(async (work: (signal: AbortSignal) => Promise<void>) => {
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

  const load = useCallback(() => read(async signal => {
    const first = await gateway.findings({ workspaceId }, { signal })
    loaded.current = true
    setPage(first)
    setError("")
  }), [gateway, read, workspaceId])

  const served = !absent?.findings
  useEffect(() => {
    if (!served) return
    loaded.current = false
    const start = () => { if (!document.hidden && !loaded.current) void load() }
    start()
    document.addEventListener("visibilitychange", start)
    return () => {
      document.removeEventListener("visibilitychange", start)
      active.current?.abort()
    }
  }, [load, served])

  async function act(work: (signal: AbortSignal) => Promise<void>) {
    setError("")
    const failure = await read(work)
    if (!(failure instanceof GatewayError && failure.member === "account")) return
    // What is shown belongs to another reader.
    loaded.current = false
    setPage(undefined)
    setRecord(undefined)
    await load()
  }
  const more = (shown: FindingsPage) => void act(async signal =>
    setPage(joined(shown, await gateway.findings({ workspaceId, cursor: shown.next }, { signal }))))
  const show = ({ scanId, findingId }: Pick<FindingAddress, "scanId" | "findingId">) => void act(async signal =>
    setRecord(await gateway.finding({ workspaceId, scanId, findingId }, { signal })))
  const older = (shown: FindingRecord) => void act(async signal => {
    const { scanId, findingId } = shown.finding
    const { history, before } = await gateway.finding({ workspaceId, scanId, findingId, before: shown.before }, { signal })
    setRecord({ ...shown, before, history: [...history, ...shown.history] })
  })
  function close() {
    setRecord(undefined)
    setError("")
  }

  const alert = error && <div role="alert" ref={element => { if (record) element?.scrollIntoView({ block: "nearest" }) }}
    className="rounded-lg border border-destructive p-3 text-sm">{error}</div>
  const shown = page?.items ?? []
  return <div className="reviews-live"><div className="review-wrap">
    <div className="review-nav row between">
      <div className="row tabs">{navigation}</div>
      {served && <div className="row actions">
        <Button disabled={busy} aria-label="Refresh" title="Refresh" variant="outline" size="icon" onClick={() => {
          setError("")
          void load()
        }}><RefreshCw /></Button>
      </div>}
    </div>
    {!record && alert}
    <section className="space-y-4">
      <h1>Workspace findings</h1>
      <p className="meta">Only approved findings are visible here. Most recent activity first.</p>
      {served && origin && <p className="meta">{origin}</p>}
      <div className="queue-list">
        {!served && <p className="empty-queue">{absent?.findings}</p>}
        {served && !page && !error && <p role="status" className="empty-queue">Loading workspace findings…</p>}
        {page && !shown.length && <div className="empty-queue"><LockKeyhole className="mx-auto mb-4" />No Findings have been promoted to this workspace.</div>}
        {shown.map(item =>
          <button type="button" disabled={busy} key={findingKey(item)} className="drow entry" onClick={() => show(item)}>
            <span className="observation"><strong>{item.title}</strong><small>{item.location}</small></span>
            <span className="pill confirmed"><CloudUpload size={14} />{stateLabel(item.state)}</span>
            <span className="checkline">{item.author || "Workspace member"} · {new Date(item.updatedAt).toLocaleString()}</span><ChevronRight className="chev" size={16} />
          </button>)}
      </div>
      {page && shown.length > 0 && <div className="flex items-center justify-between gap-3">
        <small role="status">{shown.length} {shown.length === 1 ? "finding" : "findings"} shown</small>
        {page.next !== null && <Button variant="outline" disabled={busy} onClick={() => more(page)}>Load more findings</Button>}
      </div>}
    </section>
    {footer}
  </div>
    <ReviewDrawer title={record && "Workspace Finding"} description={workspace + " · Workspace findings"} busy={busy} dismiss={close}>
      {alert}
      {record && <>
        {origin && <p className="notice">{origin}</p>}
        <Projection own={record.own} finding={record.finding} history={record.history} workspace={workspace} publishedAt={record.publishedAt}
          excerpt={absent?.excerpt ? <p className="code-note">{absent.excerpt}</p> : gateway.excerpt &&
            <LocalExcerpt showLocation={false} key={findingKey(record.finding)} gateway={gateway} workspaceId={workspaceId} finding={record.finding} />} />
        {record.before !== null && <Button disabled={busy} variant="outline" onClick={() => older(record)}>Load older history</Button>}
        <Button variant="outline" disabled={busy} onClick={close}>Workspace findings <ArrowRight /></Button>
      </>}
    </ReviewDrawer>
  </div>
}
