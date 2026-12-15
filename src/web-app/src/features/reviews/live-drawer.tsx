import { useLayoutEffect, useRef, type ReactNode } from "react"
import { ArrowRight, ChevronRight, GitBranch, RotateCcw } from "lucide-react"
import { Button } from "@epic/web-ui/components/button"
import { Sheet, SheetContent, SheetDescription, SheetTitle } from "../../components/ui/sheet"
import { ActivityLog, RunStatus } from "./live-activity"
import { inProgress } from "./live-timeline"
import type { Pin, Preview, Scan } from "./live-tools"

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

export function Evidence({ scan, index, proceed }: { scan: Scan; index: number; proceed: () => void }) {
  const report = scan.assignments[index]
  if (!report) return null
  const selected = index === scan.assignments.findIndex(item => item?.verdict === "flag")
  const proof = selected ? scan.verification : null
  const finding = selected && scan.finding
  const label = report.verdict !== "flag" ? "Agent report · no Flag" : finding ?
    scan.publishedAt ? "Promoted Finding · evidence stays private" : "Local Finding · independently confirmed" :
    proof?.result.verdict === "refuted" ? "Local Flag · ruled out" : "Unverified local Flag"
  return <>
    <span className="notice">{label}</span>
    <section><h3>Review question</h3><p>{scan.intent.question}</p></section>
    <section><h3>Observation</h3><p>{report.title}</p>{report.impact && <p>{report.impact}</p>}</section>
    {report.file && <section><h3>Source on this PC</h3><p>{report.file} · Line {report.line}</p></section>}
    <section><h3>Investigator evidence</h3>
      <p>{report.evidence || "No violation reported."}</p>
      <p>Agent {index + 1} · {report.model} · {moment(report.finished)}</p>
    </section>
    {report.control && <section><h3>Counterexample</h3><p>{report.control}</p></section>}
    {proof && <>
      <section><h3>Independent check · {proof.result.verdict}</h3><p>{proof.result.evidence}</p></section>
      {proof.result.control && <section><h3>Control</h3><p>{proof.result.control}</p></section>}
      <Facts rows={[
        ["Verifier", proof.result.model], ["Checked", moment(proof.result.finished)],
        ["Branch", <Branch name={proof.branch} />], ["Execution", "Clean before and after · committed files only"],
        ["HEAD", <code className="commit-sha">{proof.head}</code>], ["Tree", proof.tree],
      ]} />
    </>}
    {!selected && report.verdict === "flag" && <p>Only the first flag in assignment order gets an independent check in this pilot.</p>}
    {finding && <Button className="primary" onClick={proceed}>{scan.publishedAt ? "Workspace receipt" : "Preview promotion"} <ArrowRight /></Button>}
  </>
}

export function Projection({ finding, workspace, publishedAt }: {
  finding: NonNullable<Scan["finding"]>; workspace: string; publishedAt?: string
}) {
  return <>
    {publishedAt ? <span role="status" className="notice">Shared in {workspace} · {moment(publishedAt)}</span> :
      <span className="notice">Everyone with Reviews access in {workspace} can read this Finding once you approve it.</span>}
    <h3>{finding.title}</h3>
    <p>{finding.impact}</p>
    <Facts rows={[
      ["Destination", workspace + " · " + finding.workspaceId],
      ["Source", finding.location], ["Branch", <Branch name={finding.branch} />], ["HEAD", <code className="commit-sha">{finding.head}</code>],
      ["Initiated by", finding.owner], ["Investigator", finding.investigator],
      ["Verification", finding.verifier + " · " + moment(finding.verifiedAt)],
      ["Origin", "Scan " + finding.scanId], ["Proof", finding.proofHash],
    ]} />
    <details><summary>All fields sent to Epic</summary><pre>{JSON.stringify(finding, null, 2)}</pre></details>
    {!publishedAt && <section><h3>Stays private</h3>
      <p>Your review question, pinned context, other observations, full evidence and source files stay out of the shared record.</p>
    </section>}
  </>
}
