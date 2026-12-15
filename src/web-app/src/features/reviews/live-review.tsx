import { useEffect, useMemo, useState } from "react"
import { Activity, ArrowRight, BadgeCheck, CircleCheck, FileLock2, Flag, GitBranch, LockKeyhole, Plus, RotateCcw, Square, Users } from "lucide-react"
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
const time = (value: string) => new Date(value).toLocaleTimeString()
const active = (scan: Scan) => ["Queued", "Running", "Investigating", "Verifying"].includes(scan.step.phase)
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

function Progress({ scan }: { scan: Scan }) {
  const events = scan.assignments.flatMap((result, index) => result ? [{ result, label: `Agent ${index + 1}` }] : [])
  if (scan.verification) events.push({ result: scan.verification.result, label: "Independent check" })
  events.sort((a, b) => Date.parse(b.result.finished) - Date.parse(a.result.finished))
  const flags = scan.assignments.filter(item => item?.verdict === "flag").length
  const start = Date.parse(scan.queuedAt)
  const span = Math.max(1000, ...events.map(e => Date.parse(e.result.finished) - start), active(scan) ? Date.now() - start : 0)
  const x = (value: string) => 12 + Math.max(0, Math.min(1, (Date.parse(value) - start) / span)) * 566
  const tracks = [...scan.assignments, ...(scan.verification ? [scan.verification.result] : [])]
  return <div className="columns">
    <section className="panel space-y-4">
      <h2 className="row"><Activity size={18} color="var(--signal)" />Review activity</h2>
      {scan.intent.checks.map((check, i) => <div className="row" key={check}>
        <strong style={{ color: i ? "var(--second)" : "var(--signal)" }}>Agent {i + 1}</strong>
        <span>{check}</span>
        <small>{scan.assignments[i]?.model ?? (active(scan) ? scan.step.phase : "No result")}</small>
      </div>)}
      {scan.verification && <div className="row"><strong style={{ color: "var(--positive)" }}>Verifier</strong>
        <span>Independent check</span><small>{scan.verification.result.model}</small></div>}
      <svg viewBox="0 0 600 125" width="100%" role="img" aria-label="Execution intervals for the investigators and the independent check">
        {[12, 125, 238, 351, 464, 578].map(p => <path key={p} d={`M${p} 5V111`} stroke="var(--border)" strokeDasharray="3 4" />)}
        {tracks.map((run, i) => {
          const y = 58 + (i - (tracks.length - 1) / 2) * 36
          const color = i === scan.assignments.length ? "var(--positive)" : i ? "var(--second)" : "var(--signal)"
          return <g key={scan.intent.checks[i] ?? "Independent check"}>
            <path d={`M12 ${y}H578`} stroke="var(--border)" />
            {run && <><path d={`M${x(run.started)} ${y}H${x(run.finished)}`} stroke={color} strokeWidth="8" strokeLinecap="round" />
              <circle cx={x(run.finished)} cy={y} r="6" fill={color} /></>}
          </g>
        })}
      </svg>
      <div className="row between"><small>Queued · {time(scan.queuedAt)}</small><small>Elapsed · {Math.round(span / 1000)}s</small></div>
      <div className="metrics"><span><b>{scan.step.completed}/{scan.manifest.agents}</b> checked</span>
        <span><b>{flags}</b> raised</span><span><b>{scan.finding ? 1 : 0}</b> confirmed</span></div>
    </section>
    <section className="panel space-y-5" aria-live="polite">
      <div className="row between"><h2>Live updates</h2><span className="badge">{scan.step.phase}</span></div>
      <ol className="events">
        {scan.publishedAt && <li><b>Promoted to workspace</b><div><time>{time(scan.publishedAt)}</time></div></li>}
        {scan.step.phase === "Verifying" && <li>Checking the first Flag independently</li>}
        {events.map(({ result, label }) => <li key={result.responseId}>
          <div className="row between"><strong>{label} · {result.verdict === "none" ? "No flag" : result.verdict}</strong><time>{time(result.finished)}</time></div>
          <div className="meta">{result.title || result.model}</div></li>)}
        <li><div className="row between"><strong>Intent frozen</strong><time>{time(scan.queuedAt)}</time></div>
          <span className="meta">{count(scan.intent.files.length, "file")} · {count(scan.intent.context.length, "source")}</span></li>
      </ol>
      {scan.notice && <p role="alert">{scan.notice}</p>}
    </section>
  </div>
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
  const polling = !paused && !edit && !approve && !shared && scans.some(active)
  const person = state?.account.owner

  useEffect(() => {
    if (busy || (person && !polling)) return
    const controller = new AbortController()
    let timer: ReturnType<typeof setTimeout>
    const update = async () => {
      try {
        const next = await api("read", {}, controller.signal)
        if (!controller.signal.aborted) {
          setState(next)
          setError("")
        }
      } catch (reason) {
        if (!controller.signal.aborted) setError(errorMessage(reason, "Live review is unavailable."))
      } finally {
        if (!controller.signal.aborted && polling) timer = setTimeout(() => { void update() }, 2500)
      }
    }
    void update()
    return () => { controller.abort(); clearTimeout(timer) }
  }, [api, busy, person, polling])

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
        select(input.scanId)
        setPaused(false)
        setShared(undefined)
        close()
      }
    })
  }
  const alert = error && <div role="alert" className="rounded-lg border border-destructive p-3 text-sm">{error}</div>
  const firstFlag = scan?.assignments.findIndex(a => a?.verdict === "flag")
  const repository = state?.repositories.find(r => r.id === scan?.repositoryId)
  return <div className="reviews-live space-y-5">
    <div className="row between">
      <div className="row">
        <Button variant={shared ? "ghost" : "secondary"} onClick={() => setShared(undefined)}><Activity />Live review</Button>
        <Button disabled={busy} variant={shared ? "secondary" : "ghost"} onClick={() => void act(async () => setShared((await api("shared")).shared ?? []))}><Users />Workspace findings</Button>
      </div>
      <div className="row">
        {!shared && scans.length > 0 && <select className="field" aria-label="Scan history" value={scan?.manifest.scanId} onChange={event => select(event.target.value)}>
          {scans.map(s => <option key={s.manifest.scanId} value={s.manifest.scanId}>{date(s.queuedAt)} · {s.step.phase}</option>)}
        </select>}
        <Button disabled={busy} variant="outline" onClick={() => void act(async () => {
          if (shared) setShared((await api("shared")).shared ?? [])
          else setState(await api("read"))
        })}>Refresh</Button>
        {!shared && <Button disabled={busy || !state?.repositories.length} onClick={() => start()}><Plus />New scan</Button>}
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
    </section> : <>
      <div className="row between">
        <div className="space-y-3"><p className="eyebrow">{workspace?.name} / {repository?.name ?? "Private review"}</p>
          <h1>{scan.intent.question}</h1>
          <div className="row meta"><GitBranch size={16} />{scan.manifest.branch}<code>{scan.manifest.head.slice(0, 10)}</code>
            <span className="badge">Private scan</span></div>
        </div>
        <div className="row">
          {active(scan) && <Button disabled={busy} variant="outline" onClick={() => void act(async () => setState(await api("stop", { scanId: scan.manifest.scanId })))}><Square />Stop</Button>}
          <Button variant="outline" onClick={() => start(scan)}><RotateCcw />Re-run</Button>
        </div>
      </div>
      <details className="brief panel"><summary><FileLock2 className="mr-2 inline" size={18} />Frozen intent · {count(scan.intent.context.length, "source")}</summary>
        <div className="mt-4"><Brief intent={scan.intent} /></div>
      </details>
      <Progress scan={scan} />
      <div className="row between meta"><span>{scan.account.owner} · {date(scan.queuedAt)}</span>
        {active(scan) && <Button variant="ghost" onClick={() => setPaused(!paused)}>{paused ? "Resume updates" : "Pause updates"}</Button>}
      </div>
      <details className="meta"><summary>Run details</summary>
        <pre className="whitespace-pre-wrap break-all">{JSON.stringify({ ...scan.manifest, assignments: scan.assignments, verification: scan.verification }, null, 2)}</pre>
      </details>
      <div className="row between"><h2>Review queue</h2><small>Evidence stays on this PC</small></div>
      {firstFlag === -1 && <div className="panel">{active(scan) ? "Waiting for agent checks." : "No Flags were raised."}</div>}
      {scan.assignments.map((flag, index) => flag?.verdict === "flag" && <article key={flag.responseId} className="panel space-y-3">
        <div className="row between"><strong className="row"><Flag size={16} />{flag.title}</strong>
          <span className="badge">{index === firstFlag && scan.finding ? scan.publishedAt ? "Promoted" : "Confirmed Finding" : "Local Flag"}</span>
        </div>
        <p>{flag.impact}</p><small>{flag.file} · Line {flag.line}</small>
        <details><summary>View evidence</summary><p>{flag.evidence}</p></details>
        {index === firstFlag && scan.verification && <div className="space-y-1">
          <strong>Independent check · {scan.verification.result.verdict}</strong>
          <p>{scan.verification.result.evidence}</p><p>Control · {scan.verification.result.control}</p></div>}
        {index !== firstFlag && <small>The first Flag used this scan’s independent check.</small>}
        {index === firstFlag && scan.finding && !scan.publishedAt && <Button onClick={() => setApprove(scan)}>Preview promotion <ArrowRight /></Button>}
      </article>)}
    </>}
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
