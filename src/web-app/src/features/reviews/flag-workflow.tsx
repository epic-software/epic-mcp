import { useState } from "react"
import { ArrowRight, BadgeCheck, CircleCheck, CircleDashed, CloudUpload, FileCode2, Flag, GitBranch, History, Search, ShieldCheck, Square } from "lucide-react"
import { Projection } from "@epic/web-features/reviews/finding-parts"
import type { ReviewGateway } from "@epic/web-features/reviews/gateway"
import { Button } from "@epic/web-ui/components/button"
import { Evidence } from "./live-drawer"
import type { LiveState, liveTools, Scan, Track } from "./live-tools"

type Api = ReturnType<typeof liveTools>
const when = (date: string) => new Date(date).toLocaleString()
const label = (state: string) => state.replace(/([a-z])([A-Z])/g, "$1 $2")
const filters = ["All", "Awaiting verification", "Findings", "Resolved", "Dismissed"] as const

export function MyFindings({ scans, open, repository }: {
  scans: Scan[]; open: (scan: Scan, index: number) => void; repository: (id: string) => string
}) {
  const [query, search] = useState("")
  const [filter, choose] = useState<typeof filters[number]>("All")
  const rows = scans.flatMap(scan => (scan.tracks ?? []).map(track => ({
    scan, track, item: scan.assignments[track.index]!, repo: repository(scan.repositoryId),
  })))
  const visible = rows.filter(({ item, track, repo }) => [item.title, item.file, repo, item.impact].join(" ")
    .toLowerCase().includes(query.trim().toLowerCase()) && (filter === "All" ||
      (filter === "Awaiting verification" ? !track.finding && track.state !== "Refuted" :
        filter === "Findings" ? !!track.finding : track.state === filter)))
  return <section className="space-y-5">
    <div className="eyebrow"><i />On this PC</div>
    <h1>My findings</h1>
    <div className="review-filters">
      <label><Search size={16} aria-hidden="true" />
        <input aria-label="Search scan findings" type="search" value={query} placeholder="Search title, file or repository" onChange={event => search(event.target.value)} />
      </label>
      <select aria-label="Filter scan findings" value={filter} onChange={event => choose(event.target.value as typeof filter)}>
        {filters.map(name => <option key={name}>{name}</option>)}
      </select>
    </div>
    <div className="queue-list" aria-label="Private review records">
      {!visible.length && <p className="empty-queue">No matching flags or findings in your latest 20 scans.</p>}
      {visible.map(({ scan, track, item, repo }) => <button type="button" key={track.flagId} className="drow entry"
        onClick={() => open(scan, track.index)}>
        <span className="observation"><strong>{item.title}</strong><small>{repo} · {item.file}:{item.line}</small></span>
        <span className={"pill " + (track.finding ? "confirmed" : track.state === "Refuted" ? "refuted" : "flag")}>
          {track.finding ? <BadgeCheck size={14} /> : <Flag size={14} />}{track.pending ? "Checking" : label(track.state)}
        </span>
        <span className="checkline">{track.publishedAt ? "Promoted" : "Private"} · {item.model}</span>
        <ArrowRight className="chev" size={16} />
      </button>)}
    </div>
    <small>Latest 20 scans · Private evidence stays on this PC</small>
  </section>
}

function Audit({ track }: { track: Track }) {
  if (!track.history.length) return null
  return <details>
    <summary><History aria-hidden="true" size={15} className="inline" /> History · {track.history.length}</summary>
    <ol className="review-trail" aria-label="Flag history">
      {[...track.history].reverse().map(({ request, proof, at, outcome, reason, state }) => <li key={request.id}>
        <strong>{outcome === "Decision" ? label(state) : (request.resolution ? "Resolution" : "Verification") + " · " +
          (outcome === "inconclusive" ? "Inconclusive" : proof ? label(state) : outcome)}</strong>
        <small>{when(at)} · {proof?.result.model || request.model}</small>
        <p><GitBranch aria-hidden="true" size={13} className="inline" /> {request.branch} · <code>{request.head.slice(0, 8)}</code></p>
        {reason && <p>{reason}</p>}
        {proof && <details>
          <summary>{proof.result.verdict === "inconclusive" ? "Inconclusive" : proof.measured ? "Boolean probe" : "Static review"} · Check details</summary>
          <p>{proof.result.evidence}</p><p>{proof.result.control}</p>
          <pre>{JSON.stringify(proof, null, 2)}</pre>
        </details>}
      </li>)}
    </ol>
  </details>
}

export function FlagWorkflow({ scan, track, api, gateway, workspace, workspaceId, busy, act, update, shared, model }: {
  scan: Scan; track: Track; api: Api; gateway: ReviewGateway; workspace: string; workspaceId: string; busy: boolean; model: string
  act: (work: () => Promise<void>) => Promise<void>; update: (result: LiveState) => void; shared: () => void
}) {
  const [mode, show] = useState<"main" | "dismiss" | "verify" | "resolve" | "share" | "stop">("main")
  const [target, setTarget] = useState<LiveState["target"]>()
  const [reason, explain] = useState("")
  const [approval, setApproval] = useState<Track["approvalDigest"]>()
  const latest = track.history.at(-1)
  const proof = track.history.filter(a => a.proof).at(-1)?.proof
  const permitted = !busy && !scan.tracks?.some(t => t.pending)
  const cmd = (action: "verify" | "resolve" | "decide" | "share" | "cancelCheck", decision?: string) => void act(async () => {
    const result = await api(action, {
      scanId: scan.manifest.scanId, flagId: track.flagId, revision: track.revision, version: scan.step.sequence,
      requestId: track.pending?.id ?? crypto.randomUUID(), head: target?.head, branch: target?.branch, decision,
      reason: decision === "Dismissed" ? reason.trim() : undefined, digest: action === "share" ? approval : undefined,
    })
    update(result)
    setTarget(undefined)
    show("main")
    explain("")
  })
  const cancel = <Button variant="outline" disabled={busy} onClick={() => show("main")}>Back to evidence</Button>
  const preview = track.preview
  if (mode === "share" && preview && approval === track.approvalDigest) return <>
    <h3>{track.publishedAt ? "Share this update?" : "Promote this finding?"}</h3>
    <Projection own={preview.finding.owner === scan.account.owner} finding={preview.finding} workspace={workspace} preview={preview} />
    <Button variant="contrast" disabled={!permitted} onClick={() => cmd("share")}><CloudUpload />
      {track.publishedAt ? "Approve update" : "Approve and promote"}
    </Button>
    {cancel}
  </>
  if (mode === "resolve" || mode === "verify") return <>
    <h3>{mode === "verify" ? "Verify this flag?" : "Verify the fix?"}</h3>
    <p>{scan.assignments[track.index]?.title}</p>
    <div className="review-state"><GitBranch size={16} />{target?.branch ?? scan.manifest.branch}
      <code className="commit-sha">{target?.head ?? scan.manifest.head}</code></div>
    <p>One independent call to {model} will use the frozen rule, both cases and {scan.intent.files.length} committed file(s).
      {mode === "resolve" ? " The original finding stays in the history." : ""}</p>
    <Button variant="contrast" disabled={!permitted} onClick={() => cmd(mode)}><ShieldCheck />Start independent check</Button>
    {cancel}
  </>
  if (mode === "dismiss") return <>
    <label>Reason for dismissal<textarea className="field" rows={3} maxLength={500} value={reason} onChange={e => explain(e.target.value)} /></label>
    <Button variant="contrast" disabled={!permitted || !reason.trim()} onClick={() => cmd("decide", "Dismissed")}>Confirm dismissal</Button>
    {cancel}
  </>
  if (mode === "stop" && track.pending) return <>
    <p>Stop this check? Its request stays in the history. No proof will be recorded.</p>
    <Button variant="contrast" disabled={busy} onClick={() => cmd("cancelCheck")}>Stop verification</Button>{cancel}
  </>
  return <>
    <div className="review-state" role="status">
      <span>{track.pending ? <CircleDashed size={16} /> : track.finding ? <CircleCheck size={16} /> : <Flag size={16} />}
        {track.pending ? "Checking" : label(track.state)}</span>
      {proof && <small>{proof.result.verdict === "inconclusive" ? "Inconclusive" : proof.measured ? "Reproduced" : "Corroborated"} · {proof.head.slice(0, 8)}</small>}
    </div>
    {latest && !latest.proof && latest.outcome !== "Decision" &&
      <small>Last request · {latest.outcome} · {when(latest.at)}</small>}
    {latest?.reason && <p className="notice">{latest.reason}</p>}
    {latest?.request.resolution && latest.proof && <section className="verification" data-verdict={latest.outcome}>
      <h3><FileCode2 size={16} />{latest.outcome === "inconclusive" ? "Resolution inconclusive" :
        latest.state === "Resolved" ? "Resolution verified" : "Original behavior still present"}</h3>
      <p>{latest.proof.result.evidence}</p>
      <small>Control · {latest.proof.result.control}</small>
    </section>}
    <div className="review-commands">
      {track.pending ? <Button variant="outline" disabled={busy} onClick={() => show("stop")}><Square />Stop check</Button> :
        !track.finding ? track.state !== "Refuted" &&
          <Button variant="contrast" disabled={!permitted} onClick={() => show("verify")}><ShieldCheck />Verify flag</Button> : <>
          {preview && <Button variant="contrast" disabled={!permitted} onClick={() => { setApproval(track.approvalDigest); show("share") }}>
            <CloudUpload />{track.publishedAt ? "Preview update" : "Preview promotion"}</Button>}
          {track.state !== "Dismissed" && <Button variant="outline" disabled={!permitted} onClick={() => void act(async () => {
            const result = await api("target", { scanId: scan.manifest.scanId })
            if (!result.target) throw new Error("No clean target is available.")
            if (track.history.some(a => a.proof && a.outcome !== "inconclusive" && a.request.head === result.target?.head))
              throw new Error("Check out a new clean commit before checking the fix.")
            setTarget(result.target)
            show("resolve")
          })}><ShieldCheck />{track.state === "Resolved" ? "Check for regression" : "Verify resolution"}</Button>}
          {["Open", "Reopened"].includes(track.state) && <Button variant="outline" disabled={!permitted} onClick={() => cmd("decide", "InProgress")}>Start work</Button>}
          {["Open", "InProgress", "Reopened"].includes(track.state) && <Button variant="outline" disabled={!permitted} onClick={() => cmd("decide", "FixProposed")}>Propose fix</Button>}
          {!["Dismissed", "Resolved"].includes(track.state) && <Button variant="ghost" disabled={!permitted} onClick={() => show("dismiss")}>Dismiss</Button>}
          {track.publishedAt && <Button variant="ghost" onClick={shared}>Workspace findings</Button>}
        </>}
    </div>
    <Evidence gateway={gateway} workspaceId={workspaceId} scan={scan} index={track.index} proceed={shared} />
    <Audit track={track} />
  </>
}
