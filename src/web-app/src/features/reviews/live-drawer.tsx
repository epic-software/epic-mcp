import { useEffect, useLayoutEffect, useRef, useState, type ReactNode } from "react"
import { ArrowRight, BadgeCheck, Bot, ChevronRight, CircleCheck, CircleHelp, CloudUpload, FileCode2, Flag, GitBranch, Quote, RotateCcw, ShieldCheck } from "lucide-react"
import { Badge } from "@epic/web-ui/components/badge"
import { Button } from "@epic/web-ui/components/button"
import { Sheet, SheetContent, SheetDescription, SheetTitle } from "../../components/ui/sheet"
import { ActivityLog, RunStatus } from "./live-activity"
import { inProgress } from "./live-timeline"
import type { LiveState, liveTools, Pin, Preview, Scan } from "./live-tools"

const moment = (value: string) => new Date(value).toLocaleString("en-GB", {
  day: "numeric", month: "short", year: "numeric", hour: "2-digit", minute: "2-digit", second: "2-digit", timeZone: "UTC",
}) + " UTC"

// Keep the same focus trap when moving between views, including from evidence to approval.
export function ReviewDrawer({ title, description, dismiss, busy, children }: {
  title?: string; description: string; dismiss: () => void; busy: boolean; children: ReactNode
}) {
  const opener = useRef<HTMLElement | null>(null)
  const heading = useRef<HTMLHeadingElement>(null)
  const sheet = useRef<HTMLDivElement>(null)
  function focusHeading() {
    sheet.current?.scrollTo(0, 0)
    heading.current?.focus({ preventScroll: true })
  }
  useLayoutEffect(() => {
    if (title && opener.current) focusHeading()
  }, [title])
  return <Sheet open={Boolean(title)} onOpenChange={open => { if (!open && !busy) dismiss() }}>
    <SheetContent ref={sheet} className="reviews-drawer" side="right" showCloseButton={!busy}
      onOpenAutoFocus={event => {
        event.preventDefault()
        opener.current = document.activeElement instanceof HTMLElement ? document.activeElement : null
        focusHeading()
      }}
      onCloseAutoFocus={event => {
        event.preventDefault()
        opener.current?.focus({ preventScroll: true })
        opener.current = null
      }}>
      <SheetTitle ref={heading} tabIndex={-1}>{title}</SheetTitle>
      <SheetDescription>{description}</SheetDescription>
      {children}
    </SheetContent>
  </Sheet>
}

function Facts({ rows }: { rows: [string, ReactNode][] }) {
  return <dl>{rows.map(([label, value]) => <div key={label}><dt>{label}</dt><dd>{value}</dd></div>)}</dl>
}

function Branch({ name }: { name: string }) {
  return <span className="branch-value"><GitBranch size={15} aria-hidden="true" />{name}</span>
}

const backlogKinds = new Map([
  ["gate", "Gate"], ["milestone", "Milestone"], ["criterion", "Acceptance test"], ["requirement", "Requirement"],
])

export function Source({ pin, children }: { pin: Pin; children?: ReactNode }) {
  const Tag = children ? "label" : "div"
  const kind = pin.source === "Designer" ? "This PC · Scenario" : pin.source === "Index" ? "Connected · Page" :
    "Connected · " + (backlogKinds.get(pin.key.split("/").at(-2) ?? "") ?? "Backlog item")
  const revision = /^\d+$/.test(pin.revision) ? "v" + pin.revision : pin.revision
  return <Tag className="pinrow">
    {children}
    <span>
      <small title={pin.key}>{pin.source} · {kind} · {revision}</small>
      <b>{pin.title}</b>
      {pin.text && <span>{pin.text}</span>}
    </span>
  </Tag>
}

export function Intent({ scan, parent, rerun }: {
  scan: Pick<Preview, "intent" | "manifest">; parent: string; rerun?: () => void
}) {
  const { intent, manifest } = scan
  return <>
    <p className="notice">{rerun ? "Locked when queued. A rerun creates a separate copy." :
      "Queueing locks this intent. You can change it later in a separate rerun."}</p>
    <Facts rows={[
      ["Question", intent.question],
      ...intent.checks.map((check, i): [string, string] => ["Agent " + (i + 1), check]),
      ["Scope", intent.files.join("\n")],
      ["Branch", <Branch name={manifest.branch} />],
      ["Commit", <code className="commit-sha">{manifest.head}</code>],
      ["Parent", parent],
    ]} />
    <section>
      <h3>{rerun ? "Frozen sources" : "Selected sources"} · {intent.context.length}</h3>
      {intent.context.map(pin => <Source key={pin.source + "/" + pin.key} pin={pin} />)}
      {!intent.context.length && <p>No Designer, Index or Backlog context attached.</p>}
    </section>
    {rerun && <Button className="primary" onClick={rerun}>Prepare a rerun <RotateCcw /></Button>}
  </>
}

export function RunDetails({ scan, inspect }: { scan: Scan; inspect: () => void }) {
  const { manifest, verification, step } = scan
  return <>
    <Facts rows={[
      ["Initiated by", <span title={scan.account.owner}>You · {moment(scan.queuedAt)}</span>],
      ["Status", <RunStatus phase={step.phase} />],
      ["Branch", <Branch name={manifest.branch} />],
      ["HEAD", <code className="commit-sha">{manifest.head}</code>],
      ...scan.intent.checks.map((_, i): [string, string] => {
        const report = scan.assignments[i]
        const status = report ? report.verdict === "flag" ? "Flag raised" : "No flag" :
          inProgress(scan) ? step.phase === "Queued" ? "Queued" : "Running" : "No report"
        return ["Agent " + (i + 1), (report?.model || manifest.model) + " · " + status]
      }),
      ["Verification", verification ? verification.result.model + " · " + verification.result.verdict :
        step.phase === "Verifying" ? "Running" : "No completed run"],
    ]} />
    <button type="button" className="jump" onClick={inspect}>Inspect immutable intent<ChevronRight size={16} /></button>
    <ActivityLog scan={scan} />
    <details><summary>Audit record</summary>
      <p>Each agent gets one step for starting and one for reporting. The independent result adds a third step to the selected flag. Checked counts completed agent reports.</p>
      <pre>{JSON.stringify(scan, null, 2)}</pre>
    </details>
  </>
}

type Finding = NonNullable<Scan["finding"]>
type LiveApi = ReturnType<typeof liveTools>

function Summary({ title, impact, status, caption }: { title: string; impact: string; status: string; caption: ReactNode }) {
  const Icon = status === "Promoted" ? CloudUpload : status === "Verified" ? BadgeCheck :
    status === "Flag" ? Flag : status === "Inconclusive" ? CircleHelp : CircleCheck
  return <section className="finding-summary">
    <div className="finding-eyeline">
      <Badge variant="ghost" className="outcome" data-status={status}><Icon aria-hidden="true" />{status}</Badge>
      {caption}
    </div>
    <h3>{title}</h3>
    {impact && impact !== title && <ShortText text={impact} />}
  </section>
}

function ShortText({ text }: { text: string }) {
  const [expanded, setExpanded] = useState(false)
  const paragraph = useRef<HTMLParagraphElement>(null)
  const [clipped, setClipped] = useState(false)
  useLayoutEffect(() => {
    const node = paragraph.current
    if (!node || expanded) return
    const measure = () => setClipped(node.scrollHeight > node.clientHeight)
    measure()
    const observer = new ResizeObserver(measure)
    observer.observe(node)
    return () => observer.disconnect()
  }, [text, expanded])
  return <div className="short-text">
    <p ref={paragraph} className={expanded ? undefined : "line-clamp-3"}>{text}</p>
    {(clipped || expanded) && <button type="button" aria-expanded={expanded} onClick={() => setExpanded(!expanded)}>
      {expanded ? "Show less" : "Show more"}
    </button>}
  </div>
}

function SourceLocation({ value }: { value: string }) {
  return <div className="source-location"><FileCode2 size={16} aria-hidden="true" /><code>{value}</code></div>
}

function LocalExcerpt({ api, finding, showLocation = true }: { api: LiveApi; finding: Finding; showLocation?: boolean }) {
  const [excerpt, setExcerpt] = useState<LiveState["excerpt"]>()
  useEffect(() => {
    const controller = new AbortController()
    void api("excerpt", { scanId: finding.scanId, digest: finding.proofHash }, controller.signal).then(result => {
      if (!controller.signal.aborted) setExcerpt(result.excerpt ?? null)
    }).catch(() => { if (!controller.signal.aborted) setExcerpt(null) })
    return () => controller.abort()
  }, [api, finding.scanId, finding.proofHash])
  if (!excerpt) return <div>
    {showLocation && <SourceLocation value={finding.location} />}
    <small className="code-note">{excerpt === null ?
      "Code unavailable on this PC at the reviewed commit." : "Reading committed code…"}</small>
  </div>
  return <figure className="local-code">
    <figcaption>{showLocation ? <SourceLocation value={finding.location} /> : <span>Reviewed code</span>}<span>Local only</span></figcaption>
    <pre tabIndex={0} aria-label="Local code at the reviewed commit"><code>{excerpt.lines.map((line, i) => {
      const n = excerpt.firstLine + i
      return <span key={n} className="source-line" data-selected={n === excerpt.line}>
        <span aria-hidden="true">{n}</span>{line}
      </span>
    })}</code></pre>
  </figure>
}

export function Evidence({ scan, index, proceed, api }: { scan: Scan; index: number; proceed: () => void; api: LiveApi }) {
  const report = scan.assignments[index]
  if (!report) return null
  const selected = index === scan.assignments.findIndex(item => item?.verdict === "flag")
  const proof = selected ? scan.verification : null
  const finding = selected && scan.finding
  const status = report.verdict !== "flag" ? "No flag" : finding ? scan.publishedAt ? "Promoted" : "Verified" :
    proof?.result.verdict === "refuted" ? "Ruled out" : proof ? "Inconclusive" : "Flag"
  return <>
    <Summary title={report.title || "Agent report"} impact={report.impact} status={status}
      caption={<span><Bot size={15} aria-hidden="true" /> Agent {index + 1} · {report.model}</span>} />
    {finding ? <LocalExcerpt key={finding.findingId} api={api} finding={finding} /> :
      report.file && <SourceLocation value={report.file + ":" + report.line} />}
    {proof ? <section className="verification" data-verdict={proof.result.verdict}>
      <h3><ShieldCheck size={16} aria-hidden="true" />Independent check · {proof.result.verdict}</h3>
      <ShortText text={proof.result.evidence} />
      <small>{proof.result.model} · {moment(proof.result.finished)}</small>
    </section> : report.verdict === "flag" && <p className="code-note">
      {inProgress(scan) ? "Awaiting independent verification." : selected ?
        "No independent result recorded." : "Only the first flag in assignment order gets an independent check in this pilot."}
    </p>}
    <blockquote className="review-question">
      <strong><Quote size={14} aria-hidden="true" />Your review question</strong>
      <ShortText text={scan.intent.question} />
    </blockquote>
    <div className="evidence-folds">
      <details>
        <summary>Investigator evidence</summary>
        <p>{report.evidence || "No violation reported."}</p>
        {report.control && <p><b>Control</b> · {report.control}</p>}
        <small>{report.model} · {moment(report.finished)}</small>
      </details>
      {proof && <details>
        <summary>Verification record</summary>
        {proof.result.control && <p><b>Control</b> · {proof.result.control}</p>}
        <Facts rows={[
          ["Verifier", proof.result.model], ["Checked", moment(proof.result.finished)],
          ["Branch", <Branch name={proof.branch} />], ["Execution", "Clean before and after · committed files only"],
          ["HEAD", <code className="commit-sha">{proof.head}</code>], ["Tree", proof.tree],
        ]} />
      </details>}
    </div>
    {finding && <Button className="primary" onClick={proceed}>{scan.publishedAt ? "Workspace receipt" : "Preview promotion"} <ArrowRight /></Button>}
  </>
}

export function Projection({ finding, workspace, publishedAt, api, owner }: {
  finding: Finding; workspace: string; publishedAt?: string; api: LiveApi; owner?: string
}) {
  return <>
    <Summary title={finding.title} impact={finding.impact} status={publishedAt ? "Promoted" : "Verified"}
      caption={publishedAt ? <span role="status">Shared in {workspace} · {moment(publishedAt)}</span> :
        <span>Private · Awaiting approval</span>} />
    {!publishedAt && <p className="notice">Members with Reviews access in {workspace} can read this Finding once you approve it.</p>}
    <Facts rows={[
      ["Source", <SourceLocation value={finding.location} />],
      ["Branch", <Branch name={finding.branch} />],
      ["HEAD", <code className="commit-sha">{finding.head}</code>],
      ["Investigator", finding.investigator],
      ["Initiated by", finding.owner === owner ? "You" : "Workspace member"],
    ]} />
    {publishedAt && <LocalExcerpt showLocation={false} key={finding.findingId} api={api} finding={finding} />}
    <section className="verification">
      <h3><ShieldCheck size={16} aria-hidden="true" />Independently verified</h3>
      <p>{finding.verifier} · {moment(finding.verifiedAt)}</p>
    </section>
    <details><summary>All fields sent to Epic</summary><pre>{JSON.stringify(finding, null, 2)}</pre></details>
    {!publishedAt && <section><h3>Stays private</h3>
      <p>Your question, context, other observations, full evidence and source code.</p>
    </section>}
  </>
}
