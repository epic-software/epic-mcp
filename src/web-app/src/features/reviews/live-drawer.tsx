import type { ReactNode } from "react"
import { ArrowRight, Bot, ChevronRight, Quote, RotateCcw, ShieldCheck } from "lucide-react"
import { Branch, Facts, LocalExcerpt, moment, ShortText, SourceLocation, Summary } from "@epic/web-features/reviews/finding-parts"
import type { ReviewGateway } from "@epic/web-features/reviews/gateway"
import { Button } from "@epic/web-ui/components/button"
import { ActivityLog, RunStatus } from "./live-activity"
import { inProgress } from "./live-timeline"
import type { Pin, Preview, Scan } from "./live-tools"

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
      ["Branch", <Branch key="Branch" name={manifest.branch} />],
      ["Commit", <code key="Commit" className="commit-sha">{manifest.head}</code>],
      ["Parent", parent],
    ]} />
    <section>
      <h3>{rerun ? "Frozen sources" : "Selected sources"} · {intent.context.length}</h3>
      {intent.context.map(pin => <Source key={pin.source + "/" + pin.key} pin={pin} />)}
      {!intent.context.length && <p>No Designer, Index or Backlog context attached.</p>}
    </section>
    {rerun && <Button variant="contrast" onClick={rerun}>Prepare a rerun <RotateCcw /></Button>}
  </>
}

export function RunDetails({ scan, inspect }: { scan: Scan; inspect: () => void }) {
  const { manifest, verification, step } = scan
  return <>
    <Facts rows={[
      ["Initiated by", <span key="Initiated by" title={scan.account.owner}>You · {moment(scan.queuedAt)}</span>],
      ["Status", <RunStatus key="Status" phase={step.phase} />],
      ["Branch", <Branch key="Branch" name={manifest.branch} />],
      ["HEAD", <code key="HEAD" className="commit-sha">{manifest.head}</code>],
      ...scan.intent.checks.map((_, i): [string, string] => {
        const report = scan.assignments[i]
        const status = report ? report.verdict === "flag" ? "Flag raised" : "No flag" :
          inProgress(scan) ? step.phase === "Queued" ? "Queued" : "Running" : "No report"
        return ["Agent " + (i + 1), (report?.model || manifest.model) + " · " + status]
      }),
      ["Verification", scan.tracks?.length ? scan.tracks.map(t => "Agent " + (t.index + 1) + " · " +
        (t.pending ? "Checking" : t.state)).join(" / ") : verification ? verification.result.model + " · " + verification.result.verdict :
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

export function Evidence({ scan, index, proceed, gateway, workspaceId }: {
  scan: Scan; index: number; proceed: () => void; gateway: ReviewGateway; workspaceId: string
}) {
  const report = scan.assignments[index]
  if (!report) return null
  const selected = index === scan.assignments.findIndex(item => item?.verdict === "flag")
  const track = scan.tracks?.find(t => t.index === index)
  const proof = track?.history.filter(a => a.proof && !a.request.resolution).at(-1)?.proof ?? (selected ? scan.verification : null)
  const finding = track?.finding ?? (selected && scan.finding)
  const status = report.verdict !== "flag" ? "No flag" : finding ? track?.publishedAt || scan.publishedAt ? "Promoted" : "Verified" :
    proof?.result.verdict === "refuted" ? "Ruled out" : proof ? "Inconclusive" : "Flag"
  return <>
    <Summary title={report.title || "Agent report"} impact={report.impact} status={status}
      caption={<span><Bot size={15} aria-hidden="true" /> Agent {index + 1} · {report.model}</span>} />
    {finding ? <LocalExcerpt key={finding.findingId} gateway={gateway} workspaceId={workspaceId} finding={finding} /> :
      report.file && <SourceLocation value={report.file + ":" + report.line} />}
    {proof ? <section className="verification" data-verdict={proof.result.verdict}>
      <h3><ShieldCheck size={16} aria-hidden="true" />{track?.history.some(a => a.request.resolution) ? "Original check" : "Independent check"} · {proof.result.verdict}</h3>
      <ShortText text={proof.result.evidence} />
      <small>{proof.result.model} · {moment(proof.result.finished)}</small>
    </section> : report.verdict === "flag" && <p className="code-note">
      {track ? "Private flag · Independent verification required" : inProgress(scan) ?
        "Awaiting completed assignments." : "No independent result. Re-run to capture a testable claim."}
    </p>}
    <blockquote className="review-question">
      <strong><Quote size={14} aria-hidden="true" />Your review question</strong>
      <ShortText text={scan.intent.question} />
    </blockquote>
    <div className="evidence-folds">
      {report.claim && <details>
        <summary>Behavior under review</summary>
        <Facts rows={[
          ["Trigger", report.claim.trigger], ["Expected", report.claim.expected], ["Reported", report.claim.observed],
          ["Control", report.claim.controlCase], ["Allowed", report.claim.controlExpected], ["Would disprove", report.claim.falsifier],
        ]} />
      </details>}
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
          ["Branch", <Branch key="Branch" name={proof.branch} />], ["Execution", "Clean before and after · committed files only"],
          ["HEAD", <code key="HEAD" className="commit-sha">{proof.head}</code>], ["Tree", proof.tree],
        ]} />
      </details>}
    </div>
    {!track && finding && <Button variant="contrast" onClick={proceed}>{scan.publishedAt ? "Workspace receipt" : "Preview promotion"} <ArrowRight /></Button>}
  </>
}
