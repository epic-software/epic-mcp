import { useEffect, useMemo, useState } from "react"
import { Activity, ArrowRight, BadgeCheck, ChevronRight, CircleCheck, Clock3, FileLock2, Flag, GitBranch, GitCommitHorizontal, LockKeyhole, Plus, RefreshCw, RotateCcw, Square, Users } from "lucide-react"
import { Monitor } from "./live-monitor"
import { checkpoints, inProgress, utc } from "./live-timeline"
import { page, type EpicFeature, type PageContext } from "@epic/web-ui/contracts"
import { Page } from "@epic/web-ui/chrome/page"
import { Button } from "@epic/web-ui/components/button"
import { Dialog, DialogContent, DialogDescription, DialogFooter, DialogHeader, DialogTitle } from "@epic/web-ui/components/dialog"
import { href, route } from "@epic/web-ui/router"
import { errorMessage } from "@epic/web-ui/tools"
import { liveTools, type LiveState, type Pin, type Preview, type Scan } from "./live-tools"
import "./live-review.css"

const liveRoute = route("workspace", "review/live")
const home = href(liveRoute, {})
export const liveReviewsFeature: EpicFeature = {
  view: "workspace", requires: "reviews",
  pages: [page(liveRoute, { needsWorkspace: true, workspaceDestination: home, nav: { label: "Live review", href: home, order: 21 } },
    (_, context) => <Page title="Live review"><LiveReview key={context.workspace?.id} context={context} /></Page>)],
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
const id = (pin: Pin) => `${pin.source}/${pin.key}`

function Brief({ intent }: { intent: Scan["intent"] }) {
  return <div className="space-y-3 text-sm">
    <strong>{intent.question}</strong>
    {intent.checks.map((check, index) => <p key={check}>Agent {index + 1} · {check}</p>)}
    <div className="rounded-lg bg-muted p-3 font-mono text-xs">{intent.files.map(file => <div key={file}>{file}</div>)}</div>
    {intent.context.map(pin => <details key={id(pin)} open>
      <summary>{pin.source} · {pin.title}</summary>
      <small>{pin.key} · {pin.revision}</small>
      <p className="mt-2 whitespace-pre-wrap">{pin.text}</p>
    </details>)}
  </div>
}

function Projection({ finding }: { finding: NonNullable<Scan["finding"]> }) {
  return <div className="space-y-2 text-sm">
    <h2 className="font-semibold">{finding.title}</h2><p>{finding.impact}</p>
    <p>{finding.location} · {finding.branch} · {finding.head}</p>
    <p>{finding.investigator} / {finding.verifier} · {date(finding.verifiedAt)}</p>
    <details><summary>All fields sent to Epic</summary>
      <pre className="mt-2 whitespace-pre-wrap break-all rounded-lg bg-muted p-3 text-xs">{JSON.stringify(finding, null, 2)}</pre>
    </details>
  </div>
}

function ReviewBoard({ scan, scans, repository, workspace, paused, pause, busy, onSelect, stop, rerun, promote }: {
  scan: Scan; scans: Scan[]; repository: string; workspace: string; paused: boolean; pause: (value: boolean) => void; busy: boolean
  onSelect: (id: string) => void; stop: () => void; rerun: () => void; promote: () => void
}) {
  const [detail, setDetail] = useState<number | "run">()
  const first = scan.assignments.findIndex(item => item?.verdict === "flag")
  const flags = scan.assignments.flatMap((item, index) => item?.verdict === "flag" ? [{ item, index }] : [])
  const show = (index?: number) => setDetail(index ?? "run")
  const result = typeof detail === "number" ? scan.assignments[detail] : undefined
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
        {pending && <Button disabled={busy} variant="outline" onClick={stop}><Square />Stop</Button>}
        <Button disabled={busy} className="primary" onClick={rerun}><RotateCcw />Re-run</Button>
      </div>
    </div>
    <details className="brief"><summary>
      <FileLock2 size={20} /><span><small>Frozen intent · {count(scan.intent.context.length, "source")}</small>
        <strong>{scan.intent.question}</strong></span><ChevronRight size={17} />
    </summary><div className="brief-body"><Brief intent={scan.intent} /></div></details>
    <Monitor scan={scan} paused={paused} pause={pause} show={show} />
    {scan.notice && <p className="mb-4" role="alert">{scan.notice}</p>}
    <section aria-label="Review queue">
      <div className="row between tabletop"><h2>Review queue</h2><small>Only promoted Findings are shared</small></div>
      <div className="queue-list">
        <div className="drow headings" aria-hidden="true"><span>Observation</span><span>Local outcome</span><span>Independent check</span><span /></div>
        {!flags.length && <div className="empty-queue">{pending ? "Waiting for agent checks." : "No flags were raised."}</div>}
        {flags.map(({item, index}) => {
          const verified = index === first && proof
          const found = index === first && scan.finding
          const ruledOut = verified && verified.result.verdict === "refuted"
          const outcome = found ? scan.publishedAt ? "Promoted" : "Confirmed Finding" : ruledOut ? "Ruled out" : "Flag"
          return <button className="drow entry" key={item.responseId} onClick={() => show(index)}>
            <span className="observation"><strong>{item.title}</strong><small>{item.file} · Line {item.line}</small></span>
            <span className={"pill " + (found ? "confirmed" : ruledOut ? "refuted" : "flag")}>
              {found ? <BadgeCheck size={14} /> : ruledOut ? <CircleCheck size={14} /> : <Flag size={14} />}{outcome}
            </span>
            <span className="checkline">{verified ? found ? "Confirmed" : ruledOut ? "Refuted" : "Inconclusive" :
              index === first && scan.step.phase === "Verifying" ? "Checking" : pending && !proof ? "Pending" : "Not checked"}</span>
            <ChevronRight className="chev" size={16} />
          </button>
        })}
      </div>
      {flags.length > 0 && <div className="row between actionline">
        <span>Private evidence on this PC</span>
        <div className="row actions">
          <Button variant="outline" onClick={() => show(first)}>View evidence <ArrowRight /></Button>
          {scan.finding && !scan.publishedAt && <Button disabled={busy} className="primary" onClick={promote}>Preview promotion <ArrowRight /></Button>}
        </div>
      </div>}
    </section>
    <Dialog open={detail !== undefined} onOpenChange={open => { if (!open) setDetail(undefined) }}>
      <DialogContent className="reviews-dialog max-h-[88vh] overflow-y-auto sm:max-w-2xl">
        <DialogHeader><DialogTitle>{result?.title || (result ? "Agent report" : "Run details")}</DialogTitle>
          <DialogDescription>{result ? "Private evidence on this PC" : scan.manifest.branch + " · " + scan.manifest.head}</DialogDescription>
        </DialogHeader>
        {result ? <div className="space-y-3 text-sm">
          <p>{result.impact}</p>
          <p>{result.file && result.file + " · Line " + result.line + " · "}{result.model}</p>
          <h3 className="font-semibold">Investigator evidence</h3><p>{result.evidence || "No violation reported."}</p>
          {result.control && <p>Control · {result.control}</p>}
          {detail === first && proof && <>
            <h3 className="font-semibold">Independent check · {proof.result.verdict}</h3>
            <p>{proof.result.evidence}</p><p>Control · {proof.result.control}</p>
            <p>{proof.result.model} · {date(proof.result.finished)}</p>
          </>}
          {detail !== first && result.verdict === "flag" && <p>Only the first flag in assignment order gets an independent check in this pilot.</p>}
        </div> : <div className="space-y-4 text-sm">
          <p>{scan.manifest.model} · Queued {date(scan.queuedAt)} · {scan.step.phase}</p>
          <p>Initiated by {scan.account.owner}</p>
          <Brief intent={scan.intent} />
          <p>Each agent gets one step for starting and one for reporting. The independent result adds a third step to the selected flag. Checked counts completed agent reports.</p>
          <ol className="space-y-2">{checkpoints(scan).map(e => <li key={e.title}><time>{utc(e.at)} UTC</time> · {e.title}<p>{e.detail}</p></li>)}</ol>
          {scan.publishedAt && <p>Promoted {date(scan.publishedAt)}</p>}
          <details><summary>Audit record</summary><pre className="whitespace-pre-wrap break-all">{JSON.stringify(scan, null, 2)}</pre></details>
        </div>}
        <DialogFooter><Button variant="outline" onClick={() => setDetail(undefined)}>Close</Button></DialogFooter>
      </DialogContent>
    </Dialog>
  </>
}

function LiveReview({ context }: { context: PageContext }) {
  const workspace = context.workspace
  const api = useMemo(() => liveTools(context.services.bridge, workspace?.id ?? ""), [context.services.bridge, workspace?.id])
  const [state, setState] = useState<LiveState>()
  const [selected, select] = useState<string>()
  const [shared, setShared] = useState<LiveState["shared"]>()
  const [edit, setEdit] = useState<Draft>()
  const [preview, setPreview] = useState<Preview>()
  const [pins, setPins] = useState<Pin[]>()
  const [approve, setApprove] = useState<Scan>()
  const [busy, setBusy] = useState(false)
  const [paused, setPaused] = useState(false)
  const [error, setError] = useState("")
  const scans = state?.scans ?? []
  const scan = scans.find(s => s.manifest.scanId === selected) ?? scans[0]
  const following = !busy && !paused && !edit && !approve && !shared
  const working = scans.some(inProgress)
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
        const next = await api("read", {}, controller.signal)
        if (!controller.signal.aborted) {
          setState(next)
          setError("")
        }
      } catch (reason) {
        if (!controller.signal.aborted) setError(errorMessage(reason, "Live review is unavailable."))
      } finally {
        reading = false
        if (!controller.signal.aborted) timer = setTimeout(() => { void update() }, working ? 1500 : 12000)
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
  }, [api, following, working])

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
    setEdit(undefined)
    setApprove(undefined)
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
        setShared(undefined)
        close()
      }
    })
  }
  const alert = error && <div role="alert" className="rounded-lg border border-destructive p-3 text-sm">{error}</div>
  const repository = state?.repositories.find(r => r.id === scan?.repositoryId)
  return <div className="reviews-live"><div className="review-wrap">
    <div className="review-nav row between">
      <div className="row tabs">
        <Button aria-pressed={!shared} variant="ghost" onClick={() => { setShared(undefined); setPaused(false) }}><Activity />Live review</Button>
        <Button aria-pressed={Boolean(shared)} disabled={busy} variant="ghost" onClick={() => void act(async () => setShared((await api("shared")).shared ?? []))}><Users />Workspace findings</Button>
      </div>
      <div className="row actions">
        <Button disabled={busy} aria-label="Refresh" title="Refresh" variant="outline" size="icon" onClick={() => void act(async () => {
          if (shared) setShared((await api("shared")).shared ?? [])
          else { setState(await api("read")); setPaused(false) }
        })}><RefreshCw /></Button>
        {!shared && <Button variant="outline" disabled={busy || !state?.repositories.length} onClick={() => start()}><Plus />New scan</Button>}
      </div>
    </div>
    {!edit && !approve && alert}
    {shared ? <section className="space-y-4"><h1>Workspace findings</h1>
      <p className="meta">Only approved Findings are visible here. Showing the latest 100.</p>
      {!shared.length && <div className="panel">No Findings have been promoted to this workspace.</div>}
      {shared.map(({ finding, publishedAt }) => <article key={finding.findingId} className="panel space-y-3">
        <div className="row"><BadgeCheck color="var(--positive)" size={18} />Promoted · {date(publishedAt)}</div><Projection finding={finding} /></article>)}
    </section> : !scan ? <section className="panel space-y-4">
      <p className="eyebrow">{workspace?.name} / Connected reviews</p>
      <h1>Which behavior should hold?</h1>
      <p>Start with a rule, choose a clean checkout and give one or two agents a specific path to trace.</p>
      <div className="row"><LockKeyhole size={16} />Flags and evidence stay on this PC. Only you can promote a confirmed Finding.</div>
      {state && !state.repositories.length && <p>Map a repository checkout in Workspace to start a scan.</p>}
      {state && !state.available && <p>Configure the signed-in Codex CLI or API access on this PC and restart Epic to run a review.</p>}
    </section> : <ReviewBoard key={scan.manifest.scanId} scan={scan} scans={scans} workspace={workspace?.name ?? "Workspace"}
      repository={repository?.name ?? "Private review"} paused={paused} pause={setPaused} busy={busy}
      onSelect={id => { select(id === scans[0]?.manifest.scanId ? undefined : id); setPaused(false) }} rerun={() => start(scan)} promote={() => setApprove(scan)}
      stop={() => void act(async () => { setPaused(false); setState(await api("stop", { scanId: scan.manifest.scanId })) })} />}
    </div>
    <Dialog open={Boolean(edit || approve)} onOpenChange={open => { if (!open && !busy) close() }}>
      <DialogContent className="reviews-dialog max-h-[88vh] overflow-y-auto sm:max-w-2xl">
        <DialogHeader>
          <DialogTitle>{approve ? "Preview promotion" : preview ? "Review the frozen brief" : edit?.parentId ? "Re-run review" : "New review scan"}</DialogTitle>
          <DialogDescription>{approve ? "Everyone admitted to this connected workspace can read the following Finding." :
            preview ? "Queueing freezes this intent. Re-run to change it later." : "Choose the behavior to review and the source files that implement it."}</DialogDescription>
        </DialogHeader>
        {alert}
        {approve?.finding && <>
          <Projection finding={approve.finding} />
          <p className="text-sm">Workspace · {approve.account.workspaceId}</p>
          <DialogFooter><Button variant="outline" disabled={busy} onClick={close}>Keep private</Button>
            <Button disabled={busy} onClick={() => void act(async () => {
              setState(await api("publish", { scanId: approve.manifest.scanId, digest: approve.step.projectionHash }))
              close()
            })}><BadgeCheck />Approve and promote</Button>
          </DialogFooter>
        </>}
        {edit && !preview && <>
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
          <fieldset className="space-y-2"><legend className="mb-2 font-semibold">Add context · {edit.pins.length} selected</legend>
            <div className="flex flex-wrap gap-2">{["Designer", "Index", "Backlog"].map(source =>
              <Button key={source} variant="outline" disabled={busy} onClick={() => void act(async () => {
                setPins((await api("sources", { source })).sources ?? [])
              })}>{source}</Button>)}</div>
            {pins && <div className="max-h-44 space-y-3 overflow-y-auto rounded-lg border p-3">
              {!pins.length && <span>No sources available.</span>}
              {pins.map(pin => <label key={id(pin)}>
                <input type="checkbox" className="mr-2" checked={edit.pins.some(p => same(p, pin) && p.revision === pin.revision)}
                  onChange={event => {
                    const remaining = edit.pins.filter(p => !same(p, pin))
                    setEdit({ ...edit, pins: event.target.checked ? [...remaining, pin] : remaining })
                  }} />{pin.title}
              </label>)}
            </div>}
            {edit.pins.map(pin => <div key={id(pin)} className="flex items-center justify-between gap-2 text-sm">
              {pin.source} · {pin.title}<Button variant="ghost" onClick={() => setEdit({ ...edit, pins: edit.pins.filter(p => !same(p, pin)) })}>Remove</Button></div>)}
          </fieldset>
          <DialogFooter><Button variant="outline" onClick={close} disabled={busy}>Cancel</Button>
            <Button disabled={busy || !edit.files.trim() || !edit.question.trim() || !edit.first.trim()} onClick={() => review("preview", edit)}>Preview intent <ArrowRight /></Button>
          </DialogFooter>
        </>}
        {edit && preview && <>
          <p className="font-mono text-xs">{preview.manifest.branch} · {preview.manifest.head}</p>
          <Brief intent={preview.intent} />
          <div className="space-y-2 rounded-lg border p-3 text-sm">
            <strong>Connected workspace · {state?.account.workspaceId}</strong>
            <p>Epic receives the scan identity, repository fingerprint, branch, commit and progress. Your private brief and Flags stay off the workspace.</p>
            <p>Queueing sends the selected files and brief to OpenAI ({preview.manifest.model}) for up to {preview.manifest.agents + 1} model calls, including one independent verification. Usage counts toward your plan or API billing. No tests are executed.</p>
            <details><summary>Device and repository enrollment</summary>
              <code className="break-all text-xs">Reviews__Devices__{state?.account.owner.slice(0, 8)}_{preview.fingerprint.slice(0, 12)}_{preview.manifest.repository.slice(0, 12)}={state?.account.owner}:{preview.fingerprint}:{preview.manifest.repository}</code>
            </details>
            {!state?.available && <p>Configure the signed-in Codex CLI or API access on this PC and restart Epic before queueing.</p>}
          </div>
          <DialogFooter><Button variant="outline" disabled={busy} onClick={() => setPreview(undefined)}>Edit brief</Button>
            <Button disabled={busy || !state?.available} onClick={() => review("queue", edit)}><CircleCheck />Queue scan</Button></DialogFooter>
        </>}
      </DialogContent>
    </Dialog>
  </div>
}
