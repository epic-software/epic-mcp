import { useCallback, useEffect, useLayoutEffect, useRef, useState, type ReactNode } from "react"
import { BadgeCheck, CircleCheck, CircleHelp, CloudUpload, FileCode2, Flag, GitBranch, ShieldCheck } from "lucide-react"
import { Badge } from "@epic/web-ui/components/badge"
import { Sheet, SheetContent, SheetDescription, SheetTitle } from "@epic/web-ui/components/sheet"
import type { FindingExcerpt, FindingReceipt, ReviewFinding, ReviewGateway } from "./gateway.ts"

// The parts of the sheet of one finding. Every value of a finding is text: it is shown as it was written, and never as Markdown or HTML.

/** The name of a state in words. A state that this version does not know keeps its own name. */
export const stateLabel = (state: string) => state.replace(/([a-z])([A-Z])/g, "$1 $2")

/** A time of the record. It is the same text for every reader. */
export const moment = (value: string) => new Date(value).toLocaleString("en-GB", {
  day: "numeric", month: "short", year: "numeric", hour: "2-digit", minute: "2-digit", second: "2-digit", timeZone: "UTC",
}) + " UTC"

// Keep the same focus trap when moving between views, including from evidence to approval.
export function ReviewDrawer({ title, description, dismiss, busy, children }: {
  title?: string; description: string; dismiss: () => void; busy: boolean; children: ReactNode
}) {
  const opener = useRef<HTMLElement | null>(null)
  const heading = useRef<HTMLHeadingElement>(null)
  const sheet = useRef<HTMLDivElement>(null)
  const focusHeading = useCallback(() => {
    sheet.current?.scrollTo(0, 0)
    heading.current?.focus({ preventScroll: true })
  }, [])
  useLayoutEffect(() => {
    if (title && opener.current) focusHeading()
  }, [title, focusHeading])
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

export function Facts({ rows }: { rows: [string, ReactNode][] }) {
  return <dl>{rows.map(([label, value]) => <div key={label}><dt>{label}</dt><dd>{value}</dd></div>)}</dl>
}

export function Branch({ name }: { name: string }) {
  return <span className="branch-value"><GitBranch size={15} aria-hidden="true" />{name}</span>
}

export function Summary({ title, impact, status, caption }: { title: string; impact: string; status: string; caption: ReactNode }) {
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

export function ShortText({ text }: { text: string }) {
  const [expanded, setExpanded] = useState(false)
  const paragraph = useRef<HTMLParagraphElement>(null)
  const [clipped, setClipped] = useState(false)
  useLayoutEffect(() => {
    const node = paragraph.current
    if (!node || expanded || !text) return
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

export function SourceLocation({ value }: { value: string }) {
  return <div className="source-location"><FileCode2 size={16} aria-hidden="true" /><code>{value}</code></div>
}

/** Reads code through the gateway of a shell that has a checkout. */
export function LocalExcerpt({ gateway, workspaceId, finding, showLocation = true }: {
  gateway: Pick<ReviewGateway, "excerpt">
  /** The workspace that the reader has open. A finding can name the workspace of its server instead. */
  workspaceId: string
  finding: ReviewFinding
  showLocation?: boolean
}) {
  const [excerpt, setExcerpt] = useState<FindingExcerpt | null>()
  const { scanId, findingId, proofHash: digest } = finding
  useEffect(() => {
    const controller = new AbortController()
    const { signal } = controller
    async function read() {
      const result = await gateway.excerpt?.({ workspaceId, scanId, findingId, digest }, { signal })
      if (!signal.aborted) setExcerpt(result?.excerpt ?? null)
    }
    read().catch(() => { if (!signal.aborted) setExcerpt(null) })
    return () => controller.abort()
  }, [gateway, workspaceId, scanId, findingId, digest])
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

/**
 * The approved text of a finding, with its history when the caller has one. Without `publishedAt` it is the preview of what a
 * person is about to approve.
 */
export function Projection({ finding, workspace, publishedAt, own = false, history, begun = true, preview, excerpt }: {
  finding: ReviewFinding; workspace: string; publishedAt?: string
  /** The reader approved this finding. */
  own?: boolean
  history?: FindingReceipt[] | null
  /** The history starts with the first entry of the finding. Without it nobody can tell who initiated the finding, and no one is named. */
  begun?: boolean
  /** The state that the person is about to approve. */
  preview?: { state: string; level: string; branch: string; head: string } | null
  /** What stands in the place of the code, for a published finding. */
  excerpt?: ReactNode
}) {
  const update = preview ?? history?.at(-1)
  const nameless = own ? "You" : "Workspace member"
  return <>
    <Summary title={finding.title} impact={finding.impact} status={publishedAt ? "Promoted" : "Verified"}
      caption={publishedAt ? <span role="status">Shared in {workspace} · {moment(publishedAt)}</span> :
        <span>Private · Awaiting approval</span>} />
    {!publishedAt && <p className="notice">Members with Reviews access in {workspace} can read this Finding once you approve it.</p>}
    <Facts rows={[
      ...(finding.repositoryName ? [["Repository", finding.repositoryName] satisfies [string, ReactNode]] : []),
      ["Source", <SourceLocation key="Source" value={finding.location} />],
      ["Branch", <Branch key="Branch" name={finding.branch} />],
      ["HEAD", <code key="HEAD" className="commit-sha">{finding.head}</code>],
      ["Investigator", finding.investigator],
      ...(begun ? [["Initiated by", history?.[0]?.author || nameless] satisfies [string, ReactNode]] : []),
    ]} />
    {update && <div className="review-state"><strong>{stateLabel(update.state)}</strong>
      <span>{update.level} · {update.branch} · <code>{update.head.slice(0, 8)}</code></span>
    </div>}
    {publishedAt && excerpt}
    <section className="verification">
      <h3><ShieldCheck size={16} aria-hidden="true" />Independently verified</h3>
      <p>{finding.verifier} · {moment(finding.verifiedAt)}</p>
    </section>
    {history && history.length > 0 && <ol className="review-trail" aria-label="Workspace history">{history.map(update =>
      <li key={update.version}><strong>{stateLabel(update.state)}</strong>
        <small>{update.author || nameless} · {moment(update.at)}</small>
        <p>{update.model} · {update.level} · <code>{update.head.slice(0, 8)}</code></p>
      </li>)}</ol>}
    {/* A record without its owner is what a server chose to answer, and not everything that the PC sent. */}
    <details><summary>{finding.owner ? "All fields sent to Epic" : "All fields of this record"}</summary><pre>{JSON.stringify(preview ?? (history ? { finding, history } : finding), null, 2)}</pre></details>
    {!publishedAt && <section><h3>Stays private</h3>
      <p>Your question, context, other observations, full evidence and source code.</p>
    </section>}
  </>
}
