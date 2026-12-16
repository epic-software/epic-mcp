import { Activity, BadgeCheck, Check, CircleCheck, CircleHelp, CircleStop, CircleX, Clock3, CloudUpload, Flag, ScanSearch, ShieldCheck } from "lucide-react"
import { Badge } from "@epic/web-ui/components/badge"
import { checkpoints, utc, type Checkpoint } from "./live-timeline"
import type { Scan } from "./live-tools"

export function RunStatus({ phase }: { phase: string }) {
  const Icon = phase === "Completed" ? CircleCheck : phase === "Failed" ? CircleX :
    phase === "Stopped" ? CircleStop : phase === "Published" ? CloudUpload : undefined
  return <Badge variant="ghost" className="livebadge" data-state={phase}>
    {Icon ? <Icon aria-hidden="true" /> : <i aria-hidden="true" />}{phase}
  </Badge>
}

const markers = {
  queued: Clock3, started: Activity, reported: Check, flagged: Flag, verifying: ScanSearch,
  confirmed: BadgeCheck, refuted: ShieldCheck, inconclusive: CircleHelp, completed: Check,
  stopped: CircleStop, failed: CircleX, promoted: CloudUpload,
}

type ActivityEntry = Pick<Checkpoint, "at" | "title" | "detail"> & { kind: Checkpoint["kind"] | "promoted" }

function ActivityItem({ kind, at, title, detail }: ActivityEntry) {
  const Icon = markers[kind]
  const timestamp = new Date(at)
  return <li data-kind={kind}>
    <span className="activity-marker" aria-hidden="true"><Icon size={13} strokeWidth={2.2} /></span>
    <div>
      <div className="activity-heading">
        <strong>{title}</strong>
        <time dateTime={timestamp.toISOString()} title={timestamp.toUTCString()}>{utc(at)}</time>
      </div>
      <p>{detail}</p>
    </div>
  </li>
}

export function ActivityLog({ scan }: { scan: Scan }) {
  return <section>
    <h3>Activity · UTC</h3>
    <ol className="activity-log" aria-label="Run activity in UTC">
      {checkpoints(scan).map((event, index) => <ActivityItem key={index} {...event} />)}
      {scan.publishedAt && <ActivityItem kind="promoted" at={Date.parse(scan.publishedAt)} title="Promoted"
        detail="Finding shared with the workspace." />}
    </ol>
  </section>
}
