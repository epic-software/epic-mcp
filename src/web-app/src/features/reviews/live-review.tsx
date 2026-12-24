import { createContext, useContext, useEffect, useMemo, useState } from "react"
import { Activity, ArrowRight, BadgeCheck, Bot, ChevronRight, CircleCheck, CloudUpload, Clock3, FileLock2, Flag, GitBranch, GitCommitHorizontal, LockKeyhole, Plus, RefreshCw, RotateCcw, Square, Users } from "lucide-react"
import { FlagWorkflow, MyFindings } from "./flag-workflow"
import { Monitor } from "./live-monitor"
import { inProgress } from "./live-timeline"
import { page, type EpicFeature, type PageContext } from "../../contracts/epic-module.ts"
import { Page } from "@epic/web-ui/chrome/page"
import { Button } from "@epic/web-ui/components/button"
import { Evidence, Intent, Projection, ReviewDrawer, RunDetails, Source } from "./live-drawer"
import { PageNavigation } from "@epic/web-ui/chrome/leave-guard"
import { href, navigateHash, route } from "@epic/web-ui/router"
import { errorMessage } from "../../tools/tool-client.ts"
import { liveTools, type LiveState, type Pin, type Preview, type Receipt, type Scan } from "./live-tools"
import "./live-review.css"

const liveRoute = route("workspace", "review/live")
const home = href(liveRoute, {})
const sharedRoute = route("workspace", "review/shared")
const sharedHref = href(sharedRoute, {})
const mineRoute = route("workspace", "review/mine")
const mineHref = href(mineRoute, {})
const ConnectedReviews = createContext(false)

// Standalone installations have local collections only.
export function WorkspaceFindingsAction() {
  const navigate = useContext(PageNavigation) ?? navigateHash
  return useContext(ConnectedReviews) ? <div className="collection-actions flex flex-wrap gap-2">
    <Button variant="outline" onClick={() => navigate(mineHref)}><LockKeyhole />My findings</Button>
    <Button variant="outline" onClick={() => navigate(sharedHref)}>
    <Users aria-hidden="true" />Workspace findings
    </Button>
  </div> : null
}

export const liveReviewsFeature: EpicFeature = {
  view: "workspace", requires: "reviews",
  Scope: ({ children }) => <ConnectedReviews.Provider value={true}>{children}</ConnectedReviews.Provider>,
  pages: [page(liveRoute, { needsWorkspace: true, workspaceDestination: home, nav: { label: "Scan", href: home, order: 21 } },
    (_, context) => <Page title="Scan"><LiveReview key={context.workspace?.id} context={context} /></Page>),
    page(mineRoute, { needsWorkspace: true, workspaceDestination: mineHref },
      (_, context) => <Page title="My findings"><LiveReview key={"mine/" + context.workspace?.id} context={context} mine /></Page>),
    page(sharedRoute, { needsWorkspace: true, workspaceDestination: sharedHref },
      (_, context) => <Page title="Workspace findings"><LiveReview key={"shared/" + context.workspace?.id} context={context} sharedView /></Page>)],
}

type Draft = {
  scanId: string; parentId?: string; repositoryId: string; question: string; first: string; second: string; files: string; pins: Pin[]
}
function draft(repositoryId: string, scan?: Scan): Draft {
  return { scanId: crypto.randomUUID(), parentId: scan?.manifest.scanId, repositoryId, question: scan?.intent.question ?? "",
    first: scan?.intent.checks[0] ?? "Trace the main path and its allowed exceptions", second: scan?.intent.checks[1] ?? "",
    files: scan?.intent.files.join("\n") ?? "", pins: scan?.intent.context ?? [] }
}
const count = (value: number, label: string) => `${value} ${label}${value === 1 ? "" : "s"}`
const date = (value: string) => new Date(value).toLocaleString()
const same = (a: Pin, b: Pin) => a.source === b.source && a.key === b.key
const findingKey = (item: { scanId: string; findingId: string }) => `${item.scanId}/${item.findingId}`
const id = (pin: Pin) => `${pin.source}/${pin.key}`

type ScanView = "run" | "intent" | "stop" | "promotion" | number
type Panel = { view: ScanView; scan: Scan } | { view: "draft"; edit: Draft } |
  { view: "receipt"; finding: NonNullable<Scan["finding"]>; publishedAt: string; history?: Receipt[] | null; before?: number | null } | { view: "about" }

const titles = {
  run: "Run details", intent: "Frozen review intent", stop: "Stop active work?", promotion: "Promote this Finding?",
  receipt: "Workspace Finding", about: "Connected Live review",
}

function AgentCell({ index, model, requested = false }: { index: number; model: string; requested?: boolean }) {
  return <span className="agent-cell"><span><Bot size={15} aria-hidden="true" />Agent {index + 1}</span>
    <small>{requested ? "Requested · " : ""}{model}</small>
  </span>
}

function ReviewBoard({ scan, scans, repository, workspace, paused, pause, busy, onSelect, open, rerun }: {
  scan: Scan; scans: Scan[]; repository: string; workspace: string; paused: boolean; pause: (value: boolean) => void; busy: boolean
  onSelect: (id: string) => void; open: (view: ScanView) => void; rerun: () => void
}) {
  const first = scan.assignments.findIndex(item => item?.verdict === "flag")
  const flags = scan.assignments.flatMap((item, index) => item?.verdict === "flag" ? [{ item, index }] : [])
  const waiting = inProgress(scan) ? scan.intent.checks.flatMap((check, index) => scan.assignments[index] ? [] : [{ check, index }]) : []
  const show = (index?: number) => open(index ?? "run")
  const proof = scan.verification
  const title = scan.intent.context.find(pin => pin.source === "Designer" && pin.title.length < 60)?.title
    ?? (scan.intent.question.length <= 56 ? scan.intent.question : repository + " review")
  const pending = inProgress(scan)
  return <>
    <div className="row between scan-line">
      <div className="eyebrow"><i />{workspace}<span>/</span>{repository}</div>
      <select className="field history" aria-label="Scan history" value={scan.manifest.scanId} onChange={event => onSelect(event.target.value)}>
        {scans.map((s, i) => <option key={s.manifest.scanId} value={s.manifest.scanId} title={date(s.queuedAt) + " · " + s.intent.question}>
          Scan {scans.length - i} · {s.manifest.parentId ? "Re-run" : "Original"}
        </option>)}
      </select>
    </div>
    <div className="row between titlebar">
      <div><h1>{title}</h1>
        <div className="row branchline">
          <span><GitBranch />{scan.manifest.branch}</span>
          <span title={scan.manifest.head}><GitCommitHorizontal />{scan.manifest.head.slice(0, 7)}</span>
          <span><LockKeyhole />Private scan</span>
        </div>
      </div>
      <div className="row actions">
        <Button variant="outline" onClick={() => show()}><Clock3 />Run details</Button>
        {pending && <Button disabled={busy} variant="outline" onClick={() => open("stop")}><Square />Stop</Button>}
        <Button disabled={busy} className="primary" onClick={rerun}><RotateCcw />Re-run</Button>
      </div>
    </div>
    <button type="button" className="brief" aria-haspopup="dialog" onClick={() => open("intent")}>
      <FileLock2 size={20} /><span><small>Frozen intent · {count(scan.intent.context.length, "source")}</small>
        <strong>{scan.intent.question}</strong></span><ChevronRight size={17} />
    </button>
    <Monitor scan={scan} paused={paused} pause={pause} show={show} />
    {scan.notice && <p className="mb-4" role="alert">{scan.notice}</p>}
    <section aria-label="Review queue">
      <div className="row between tabletop"><h2>Review queue</h2><small>Only promoted Findings are shared</small></div>
      <div className="queue-list assignments">
        <div className="drow headings" aria-hidden="true"><span>Observation</span><span>Agent / model</span><span>Local outcome</span><span>Independent check</span><span /></div>
        {waiting.map(({ check, index }) => <button type="button" key={index} className="drow entry" onClick={() => show()}>
          <span className="observation"><strong>{check}</strong></span>
          <AgentCell index={index} model={scan.manifest.model} requested />
          <span className="pill"><Clock3 size={14} />{scan.step.phase === "Queued" ? "Queued" : "Running"}</span>
          <span className="checkline">Awaiting report</span><ChevronRight className="chev" size={16} />
        </button>)}
        {!flags.length && !waiting.length && <div className="empty-queue">{pending ? "Waiting for agent checks." : "No flags were raised."}</div>}
        {flags.map(({item, index}) => {
          const track = scan.tracks?.find(t => t.index === index)
          const verified = track?.history.filter(a => a.proof && !a.request.resolution).at(-1)?.proof ?? (index === first && proof)
          const found = track?.finding ?? (index === first && scan.finding)
          const ruledOut = verified && verified.result.verdict === "refuted"
          const outcome = track?.pending ? "Checking" : track?.finding ? track.state === "Open" ?
            track.publishedAt ? "Promoted" : "Verified" : track.state.replace(/([a-z])([A-Z])/g, "$1 $2") : found ? scan.publishedAt ? "Promoted" : "Confirmed Finding" : ruledOut ? "Ruled out" : "Flag"
          return <button type="button" className="drow entry" key={item.responseId} onClick={() => show(index)}>
            <span className="observation"><strong>{item.title}</strong><small>{item.file} · Line {item.line}</small></span>
            <AgentCell index={index} model={item.model} />
            <span className={"pill " + (found ? "confirmed" : ruledOut ? "refuted" : "flag")}>
              {found ? <BadgeCheck size={14} /> : ruledOut ? <CircleCheck size={14} /> : <Flag size={14} />}{outcome}
            </span>
            <span className="checkline">{track?.pending ? "Verifying" : track?.finding && verified ? verified.measured ? "Reproduced" : "Corroborated" :
              track && !verified ? "Verify flag" : verified ? found ? "Confirmed" : ruledOut ? "Refuted" : "Inconclusive" :
              index === first && scan.step.phase === "Verifying" ? "Checking" : pending && !proof ? "Pending" : "Not checked"}</span>
            <ChevronRight className="chev" size={16} />
          </button>
        })}
      </div>
      {flags.length > 0 && <div className="row between actionline">
        <span>Private evidence on this PC</span>
        <div className="row actions">
          <Button variant="outline" onClick={() => show(first)}>View evidence <ArrowRight /></Button>
          {scan.finding && <Button disabled={busy} className="primary" onClick={() => open("promotion")}>
            {scan.publishedAt ? "Workspace receipt" : "Preview promotion"} <ArrowRight />
          </Button>}
        </div>
      </div>}
    </section>
  </>
}

function LiveReview({ context, sharedView = false, mine = false }: { context: PageContext; sharedView?: boolean; mine?: boolean }) {
  const navigate = useContext(PageNavigation) ?? navigateHash
  const workspace = context.workspace
  const api = useMemo(() => liveTools(context.services.bridge, workspace?.id ?? ""), [context.services.bridge, workspace?.id])
  const [state, setState] = useState<LiveState>()
  const [selected, select] = useState<string>()
  const shared = state?.shared ?? []
  const [panel, setPanel] = useState<Panel>()
  const edit = panel?.view === "draft" ? panel.edit : undefined
  const setEdit = (edit: Draft) => setPanel({ view: "draft", edit })
  const [preview, setPreview] = useState<Preview>()
  const [pins, setPins] = useState<Pin[]>()
  const [busy, setBusy] = useState(false)
  const [paused, setPaused] = useState(false)
  const [error, setError] = useState("")
  const scans = state?.scans ?? []
  const scan = scans.find(s => s.manifest.scanId === selected) ?? scans[0]
  const approve = panel?.view === "promotion" ? panel.scan : undefined
  const following = sharedView ? !state && !busy : !busy && !paused && !edit && !approve && panel?.view !== "receipt"
  const workspaceName = workspace?.name ?? "Workspace"
  // Another worker can queue a scan while this panel is open. Keep following the record the user chose.
  const target = panel && "scan" in panel ? scans.find(s => s.manifest.scanId === panel.scan.manifest.scanId) ?? panel.scan : undefined
  const label = (id: string) => {
    const position = scans.findIndex(s => s.manifest.scanId === id)
    return "Scan " + (position < 0 ? id : scans.length - position)
  }
  const repoName = (id: string) => state?.repositories.find(r => r.id === id)?.name ?? "Private review"
  const title = !panel ? undefined : typeof panel.view === "number" ? "Review evidence" :
    panel.view === "draft" ? preview ? "Review the frozen brief" : edit?.parentId ? "Prepare a rerun" : "New scan" : titles[panel.view]
  const description = [workspaceName,
    edit ? repoName(edit.repositoryId) : target ? repoName(target.repositoryId) : undefined,
    edit ? edit.parentId ? "Based on " + label(edit.parentId) : "Editable draft" :
      target ? label(target.manifest.scanId) : panel?.view === "receipt" ? "Workspace findings" : "Findings",
  ].filter(Boolean).join(" · ")
  const working = scans.some(s => inProgress(s) || s.tracks?.some(t => t.pending))
  const track = target?.tracks?.find(t => t.index === panel?.view)
  useEffect(() => {
    if (!following) return
    const controller = new AbortController()
    let timer: ReturnType<typeof setTimeout>
    let reading = false
    const update = async () => {
      if (reading || document.hidden || controller.signal.aborted) return
      clearTimeout(timer)
      reading = true
      try {
        const next = await api(sharedView ? "shared" : "read", {}, controller.signal)
        if (!controller.signal.aborted) {
          setState(next)
          setError("")
        }
      } catch (reason) {
        if (!controller.signal.aborted) setError(errorMessage(reason, "Scan is unavailable."))
      } finally {
        reading = false
        if (!sharedView && !controller.signal.aborted) timer = setTimeout(() => { void update() }, working ? 1500 : 12000)
      }
    }
    const resume = () => { if (!document.hidden) void update() }
    document.addEventListener("visibilitychange", resume)
    void update()
    return () => {
      controller.abort()
      clearTimeout(timer)
      document.removeEventListener("visibilitychange", resume)
    }
  }, [api, following, working, sharedView])

  async function act(work: () => Promise<void>) {
    setBusy(true)
    setError("")
    try { await work() } catch (reason) { setError(errorMessage(reason, "Check the connection and try again.")) }
    finally { setBusy(false) }
  }
  function start(original?: Scan) {
    setEdit(draft(original?.repositoryId ?? state?.repositories[0]?.id ?? "", original))
    setPreview(undefined)
    setPins(undefined)
    setError("")
  }
  function close() {
    setPanel(undefined)
    setPreview(undefined)
    setPins(undefined)
    setError("")
  }
  function review(action: "queue" | "preview", input: Draft) {
    void act(async () => {
      const result = await api(action, {
        scanId: input.scanId, parentId: input.parentId, repositoryId: input.repositoryId, question: input.question,
        checks: [input.first.trim(), input.second.trim()].filter(Boolean), files: input.files.split("\n").map(x => x.trim()).filter(Boolean),
        context: input.pins.map(({ source, key, revision }) => ({ source, key, revision })), digest: preview?.manifest.digest,
      })
      if (action === "preview") {
        setState(current => current && { ...current, account: result.account, available: result.available })
        setPreview(result.preview ?? undefined)
      } else {
        setState(result)
        select(undefined)
        setPaused(false)
        close()
      }
    })
  }
  const alert = error && <div role="alert" ref={element => { if (panel) element?.scrollIntoView({ block: "nearest" }) }} className="rounded-lg border border-destructive p-3 text-sm">{error}</div>
  function showShared() {
    if (!sharedView) navigate(sharedHref)
    else close()
  }
  function checkWorkspace(result: LiveState) {
    if (result.account.owner !== state?.account.owner || result.account.workspaceId !== state.account.workspaceId) {
      setState(undefined)
      close()
      throw new Error("The connected account changed. Refresh workspace findings.")
    }
  }
  function moreFindings() {
    if (!state?.next) return
    void act(async () => {
      const result = await api("shared", { cursor: state.next })
      checkWorkspace(result)
      // A later page can repeat a finding that is already shown. The list keeps the row it shows and adds the others.
      const shown = new Set(shared.map(findingKey))
      const added = (result.shared ?? []).filter(item => {
        const key = findingKey(item)
        if (shown.has(key)) return false
        shown.add(key)
        return true
      })
      setState({ ...result, shared: [...shared, ...added] })
    })
  }
  function loadDetail(scanId: string, findingId: string, before?: number) {
    void act(async () => {
      const result = await api("detail", { scanId, findingId, before })
      checkWorkspace(result)
      if (!result.detail) throw new Error("This finding is no longer available.")
      const detail = result.detail
      setPanel(current => {
        if (!before) return { view: "receipt", ...detail }
        if (current?.view !== "receipt" || current.finding.findingId !== findingId) return current
        return { ...current, before: detail.before, history: [...detail.history, ...current.history ?? []] }
      })
    })
  }
  function showFinding(item: Scan) {
    if (!item.finding) return
    setPanel(item.publishedAt ? { view: "receipt", finding: item.finding, publishedAt: item.publishedAt } :
      { view: "promotion", scan: item })
  }
  return <div className="reviews-live"><div className="review-wrap">
    <div className="review-nav row between">
      <div className="row tabs">
        <Button aria-pressed={!sharedView && !mine} variant="ghost" onClick={() => sharedView || mine ? navigate(home) : setPaused(false)}><Activity />Scan</Button>
        <Button aria-pressed={mine} variant="ghost" onClick={() => navigate(mineHref)}><LockKeyhole />My findings</Button>
        <Button aria-pressed={sharedView} disabled={busy} variant="ghost" onClick={showShared}><Users />Workspace findings</Button>
      </div>
      <div className="row actions">
        <Button disabled={busy} aria-label="Refresh" title="Refresh" variant="outline" size="icon" onClick={() => void act(async () => {
          setState(await api(sharedView ? "shared" : "read"))
          setPaused(false)
        })}><RefreshCw /></Button>
        {!sharedView && !mine && <Button variant="outline" disabled={busy || !state?.repositories.length} onClick={() => start()}><Plus />New scan</Button>}
      </div>
    </div>
    {!panel && alert}
    {mine ? <MyFindings scans={scans} repository={repoName} open={(target, index) => setPanel({ view: index, scan: target })} />
      : sharedView ? <section className="space-y-4"><h1>Workspace findings</h1>
      <p className="meta">Only approved findings are visible here. Most recent activity first.</p>
      <div className="queue-list">
        {!state && !error && <p role="status" className="empty-queue">Loading workspace findings…</p>}
        {state && !shared.length && <div className="empty-queue"><LockKeyhole className="mx-auto mb-4" />No Findings have been promoted to this workspace.</div>}
        {shared.map(item =>
          <button type="button" disabled={busy} key={findingKey(item)} className="drow entry"
            onClick={() => loadDetail(item.scanId, item.findingId)}>
            <span className="observation"><strong>{item.title}</strong><small>{item.location}</small></span>
            <span className="pill confirmed"><CloudUpload size={14} />{item.state.replace(/([a-z])([A-Z])/g, "$1 $2")}</span>
            <span className="checkline">{item.author || "Workspace member"} · {date(item.updatedAt)}</span><ChevronRight className="chev" size={16} />
          </button>)}
      </div>
      {state && shared.length > 0 && <div className="flex items-center justify-between gap-3">
        <small role="status">{shared.length} {shared.length === 1 ? "finding" : "findings"} shown</small>
        {state.next && <Button variant="outline" disabled={busy} onClick={moreFindings}>Load more findings</Button>}
      </div>}
    </section> : !scan ? <section className="panel space-y-4">
      <p className="eyebrow">{workspace?.name} / Connected reviews</p>
      <h1>Which behavior should hold?</h1>
      <p>Start with a rule, choose a clean checkout and give one or two agents a specific path to trace.</p>
      <div className="row"><LockKeyhole size={16} />Flags and evidence stay on this PC. Only you can promote a confirmed Finding.</div>
      {state && !state.repositories.length && <p>Map a repository checkout in Workspace to start a scan.</p>}
      {state && !state.available && <p>Configure the signed-in Codex CLI or API access on this PC and restart Epic to run a review.</p>}
    </section> : <ReviewBoard key={scan.manifest.scanId} scan={scan} scans={scans} workspace={workspaceName}
      repository={repoName(scan.repositoryId)} paused={paused} pause={setPaused} busy={busy}
      onSelect={id => { select(id === scans[0]?.manifest.scanId ? undefined : id); setPaused(false) }} rerun={() => start(scan)}
      open={view => view === "promotion" ? showFinding(scan) : setPanel({ view, scan })} />}
      <footer className="row between review-help">
        <span className="row"><LockKeyhole size={14} />Only approved Findings are shared</span>
        <button type="button" className="row" onClick={() => setPanel({ view: "about" })}>How this works <ChevronRight size={14} /></button>
      </footer>
    </div>
    <ReviewDrawer title={title} description={description} busy={busy} dismiss={close}>
      {alert}
      {panel?.view === "about" && <>
        <p>Queue a scan to lock its question, selected sources and commit. A rerun starts with a separate editable copy.</p>
        <p>Open Run details to see the timeline in UTC. Pause following to read the chart while checks continue. Replay uses recorded events.</p>
        <p>Open any private flag to request a separate check. Corroborated means an independent code review agrees. Reproduced also requires both executable cases to match. Preview each update before sharing it.</p>
      </>}
      {target && panel?.view === "run" && <RunDetails scan={target} inspect={() => setPanel({ view: "intent", scan: target })} />}
      {target && panel?.view === "intent" && <Intent scan={target} parent={target.manifest.parentId ? label(target.manifest.parentId) : "Original"}
        rerun={() => start(target)} />}
      {target && track && <FlagWorkflow key={track.flagId} api={api} track={track} scan={target} model={state!.model}
        workspace={workspaceName} act={act} update={result => { setState(result); setPaused(false) }}
        busy={busy} shared={showShared} />}
      {target && !track && typeof panel?.view === "number" && <Evidence api={api} scan={target} index={panel.view} proceed={() => showFinding(target)} />}
      {target && panel?.view === "stop" && <>
        <p>{inProgress(target) ? "Stop the current work and keep partial evidence locally? A stopped verification cannot create a Finding." :
          "The work has already finished."}</p>
        <Button variant="outline" disabled={busy || !inProgress(target)} onClick={() => void act(async () => {
          setState(await api("stop", { scanId: target.manifest.scanId }))
          setPaused(false)
          close()
        })}>Stop work</Button>
      </>}
      {panel?.view === "receipt" && <>
        <Projection api={api} owner={state?.account.owner} finding={panel.finding} history={panel.history} workspace={workspaceName} publishedAt={panel.publishedAt} />
        {panel.before && <Button disabled={busy} variant="outline"
          onClick={() => loadDetail(panel.finding.scanId, panel.finding.findingId, panel.before ?? undefined)}>Load older history</Button>}
        <Button variant="outline" disabled={busy} onClick={showShared}>Workspace findings <ArrowRight /></Button>
      </>}
      {approve?.finding && <>
        <Projection api={api} owner={state?.account.owner} finding={approve.finding} workspace={workspaceName} />
        <Button className="primary" disabled={busy} onClick={() => void act(async () => {
          const result = await api("publish", { scanId: approve.manifest.scanId, digest: approve.step.projectionHash })
          setState(result)
          const published = result.scans?.find(item => item.manifest.scanId === approve.manifest.scanId)
          if (published?.finding && published.publishedAt) showFinding(published)
          else close()
        })}><CloudUpload />Approve and promote</Button>
        <Button variant="outline" disabled={busy} onClick={close}>Keep private</Button>
      </>}
      {edit && !preview && <>
        <p className="notice">Choose a clean checkout and the files that implement the behavior. Preview the intent before queueing.</p>
        <label>Repository<select className="field" disabled={Boolean(edit.parentId)} value={edit.repositoryId}
          onChange={event => setEdit({ ...edit, repositoryId: event.target.value })}>
          {state?.repositories.map(repo => <option key={repo.id} value={repo.id}>{repo.name}</option>)}
        </select></label>
        <label>Review question<textarea className="field" maxLength={3000} placeholder="Can any entry point cancel a dispatched order?"
          value={edit.question} onChange={event => setEdit({ ...edit, question: event.target.value })} /></label>
        <label>Tracked files, one path per line<textarea className="field" placeholder="src/Orders/Cancel.cs"
          value={edit.files} onChange={event => setEdit({ ...edit, files: event.target.value })} /></label>
        <label>First check<input className="field" value={edit.first} onChange={event => setEdit({ ...edit, first: event.target.value })} /></label>
        <label>Parallel check (optional)<input className="field" placeholder="Trace alternative entry points" value={edit.second}
          onChange={event => setEdit({ ...edit, second: event.target.value })} /></label>
        <fieldset><legend>Choose sources · {edit.pins.length}</legend>
          <div className="mb-3 flex flex-wrap gap-2">{["Designer", "Index", "Backlog"].map(source =>
            <Button key={source} variant="outline" disabled={busy} onClick={() => void act(async () => {
              setPins((await api("sources", { source })).sources ?? [])
            })}>{source}</Button>)}</div>
          {pins && !pins.length && <p>No sources available.</p>}
          {[
            ...edit.pins.filter(item => !pins?.some(p => same(p, item) && p.revision === item.revision)),
            ...(pins ?? []),
          ].map(pin =>
            <Source key={id(pin) + "/" + pin.revision} pin={pin}>
              <input type="checkbox" aria-label={pin.title} checked={edit.pins.some(p => same(p, pin) && p.revision === pin.revision)}
                onChange={event => {
                  const remaining = edit.pins.filter(p => !same(p, pin))
                  setEdit({ ...edit, pins: event.target.checked ? [...remaining, pin] : remaining })
                }} />
            </Source>)}
        </fieldset>
        <Button className="primary" disabled={busy || !edit.files.trim() || !edit.question.trim() || !edit.first.trim()} onClick={() => review("preview", edit)}>Preview intent <ArrowRight /></Button>
        <Button variant="outline" onClick={close} disabled={busy}>Cancel</Button>
      </>}
      {edit && preview && <>
        <Intent scan={preview} parent={edit.parentId ? label(edit.parentId) : "Original"} />
        <section>
          <h3>Connected workspace · {state?.account.workspaceId}</h3>
          <p>Epic receives the scan identity, repository fingerprint, branch, commit and progress. Your private brief and Flags stay off the workspace.</p>
          <p>Queueing sends the selected files and brief to OpenAI ({preview.manifest.model}) for {preview.manifest.agents} investigator call(s). Verification is separate and uses one call per selected flag. Usage counts toward your plan or API billing.</p>
          <details><summary>Device and repository enrollment</summary>
            <code className="break-all text-xs">Reviews__Devices__{state?.account.owner.slice(0, 8)}_{preview.fingerprint.slice(0, 12)}_{preview.manifest.repository.slice(0, 12)}={state?.account.owner}:{preview.fingerprint}:{preview.manifest.repository}</code>
          </details>
          {!state?.available && <p>Configure the signed-in Codex CLI or API access on this PC and restart Epic before queueing.</p>}
        </section>
        <Button className="primary" disabled={busy || !state?.available} onClick={() => review("queue", edit)}><CircleCheck />Queue scan</Button>
        <Button variant="outline" disabled={busy} onClick={() => setPreview(undefined)}>Edit brief</Button>
      </>}
    </ReviewDrawer>
  </div>
}
