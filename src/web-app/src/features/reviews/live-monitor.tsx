import { useEffect, useId, useState, type PointerEvent } from "react"
import { Activity, BadgeCheck, Check, CircleCheck, Clock3, Flag, Pause, Play, RotateCcw, SkipForward, X } from "lucide-react"
import { RunStatus } from "./live-activity"
import type { Scan } from "./live-tools"
import { checkpoints, duration, inProgress, utc, type Checkpoint } from "./live-timeline"

function Plot({ events, index, until, scan, seek }: {
  events: Checkpoint[]; index: number; until: number; scan: Scan; seek: (index: number) => void
}) {
  const id = useId()
  const [peek, setPeek] = useState<number>()
  const start = events[0].at
  const last = events.length - 1
  const current = events[index]
  const at = index === last ? until : current.at
  const width = Math.max(4000, Math.ceil((until - start) / 4000) * 4000)
  const x = (ms: number) => 10 + Math.min(1, (ms - start) / width) * 688
  const colors = ["var(--signal)", "var(--violet)"]
  const verifying = scan.assignments.findIndex(a => a?.verdict === "flag")
  const total = (n: number) => scan.tracks?.some(t => t.index === n && (t.pending || t.history.some(a => a.proof))) ||
    n === verifying && (scan.verification || scan.timing?.verifying || scan.step.phase === "Verifying") ? 3 : 2
  const y = (level: number, n: number) => 144 - level * 40 + (scan.manifest.agents === 1 ? 0 : n ? 2 : -2)
  const trace = (n: number) => events.slice(0, index + 1).map((event, i) => {
    const end = x(event.at)
    const height = y(event.steps[n], n)
    if (!i) return "M10 " + height
    const before = events[i - 1]
    const bend = Math.min(70, (end - x(before.at)) * .55)
    return "C" + (end - bend) + " " + y(before.steps[n], n) + " " + (end - bend) + " " + height + " " + end + " " + height
  }).join(" ") + " H" + x(at)
  const cursor = peek === undefined ? undefined : events[Math.min(last, peek)]
  function nearest(event: PointerEvent<HTMLElement>) {
    const area = event.currentTarget.getBoundingClientRect()
    const position = (event.clientX - area.left) / area.width * 708
    return events.reduce((best, e, i) =>
      Math.abs(x(e.at) - position) <= Math.abs(x(events[best].at) - position) ? i : best, 0)
  }
  return <section className="scope panel" aria-label="Review activity chart">
    <div className="row between">
      <h2 className="row"><Activity size={18} className="signal-ink" />Review activity</h2>
      <span className="mono row"><Clock3 size={14} />{duration(at - start)}</span>
    </div>
    <div className="series">
      {scan.intent.checks.map((check, n) => <div key={n} title={check}>
        <div className="series-label"><i style={{ background: colors[n] }} /><span>Agent {n + 1} · {check}</span></div>
        <strong>{current.steps[n]} <span>/ {total(n)} steps</span></strong>
      </div>)}
    </div>
    <div className="plot" onPointerLeave={() => setPeek(undefined)} onPointerMove={event => setPeek(nearest(event))}>
      <svg viewBox="0 0 708 160" preserveAspectRatio="none" role="img"
        aria-label={current.steps.map((n, i) => "Agent " + (i + 1) + " completed " + n + " of " + total(i) + " steps").join(". ")}>
        {[0, 1, 2, 3].map(n => <path key={n} d={"M10 " + (144 - n * 40) + "h688"} stroke="var(--border)" strokeDasharray="3 5" />)}
        {Array.from({ length: 9 }, (_, i) => <path key={i} d={"M" + (10 + 86 * i) + " 12V144"} stroke="var(--border)" strokeOpacity=".53" />)}
        <path d={"M" + x(at) + " 12V144"} stroke="var(--muted-foreground)" strokeDasharray="4 4" />
        {scan.intent.checks.map((_, n) => {
          const color = colors[n], path = trace(n), fill = id + "-line-" + n
          return <g key={n}>
            <defs><linearGradient id={fill} x1="0" x2="0" y1="0" y2="1">
              <stop stopColor={color} stopOpacity=".33" /><stop offset="1" stopColor={color} stopOpacity=".01" />
            </linearGradient></defs>
            <path d={path + " L" + x(at) + " 148 L10 148Z"} fill={"url(#" + fill + ")"} />
            <path d={path} fill="none" stroke={color} strokeWidth="2.5" vectorEffect="non-scaling-stroke" />
          </g>
        })}
        {cursor && <path d={"M" + x(cursor.at) + " 12V144"} stroke="var(--foreground)" strokeDasharray="2 3" />}
      </svg>
      {current.steps.map((level, n) => <i key={n} className="beacon" aria-hidden="true"
        style={{ left: 100 * x(at) / 708 + "%", top: 100 * y(level, n) / 160 + "%", color: colors[n] }} />)}
      {cursor && <span className="chart-tip" aria-hidden="true">{duration(cursor.at - start)} · {cursor.title}</span>}
      <input type="range" min={0} max={last} value={index} aria-label="Review checkpoint"
        aria-valuetext={duration(current.at - start) + " " + current.title}
        onPointerDown={event => { event.preventDefault(); event.currentTarget.focus(); seek(nearest(event)) }}
        onChange={event => seek(Number(event.target.value))} />
    </div>
    <div className="axis mono">{[0, 1, 2, 3, 4].map(n => <span key={n}>{duration(width * n / 4)}</span>)}</div>
    <div className="metrics grid grid-cols-3">
      <div><CircleCheck size={16} /><b>{current.checked}</b><span>Checked</span></div>
      <div><Flag size={16} /><b>{current.open}</b><span>Open {current.open === 1 ? "flag" : "flags"}</span></div>
      <div><BadgeCheck size={16} /><b>{current.confirmed}</b><span>Confirmed</span></div>
    </div>
  </section>
}

export function Monitor({ scan, paused, pause, show }: {
  scan: Scan; paused: boolean; pause: (value: boolean) => void; show: (index?: number) => void
}) {
  const live = inProgress(scan) || !!scan.tracks?.some(t => t.pending)
  const events = checkpoints(scan)
  const last = events.length - 1
  const [frame, setFrame] = useState<number>()
  const [playing, setPlaying] = useState(false)
  const [clock, setClock] = useState(Date.now)
  const index = Math.min(frame ?? last, last)
  useEffect(() => {
    if (!live || paused) return
    const timer = setInterval(() => setClock(Date.now()), 1000)
    return () => clearInterval(timer)
  }, [live, paused])
  useEffect(() => {
    if (!playing) return
    const timer = setTimeout(() => {
      if (index + 1 >= last) { setPlaying(false); setFrame(undefined) }
      else setFrame(index + 1)
    }, 1400)
    return () => clearTimeout(timer)
  }, [playing, index, last])
  const seek = (n: number) => {
    setPlaying(false)
    setFrame(n === last ? undefined : n)
    if (live) pause(n < last)
  }
  const elapsedEnd = Math.max(events[last].at, live ? clock : scan.timing?.ended ? Date.parse(scan.timing.ended) : 0)
  const state = playing ? "Replaying" : frame !== undefined || paused ? "Paused" :
    scan.tracks?.some(t => t.pending) || scan.step.phase === "Verifying" ? "Verifying" : scan.step.phase === "Published" ? "Completed" : scan.step.phase
  const date = new Date(scan.queuedAt).toLocaleDateString("en-GB", { day: "numeric", month: "short", year: "numeric", timeZone: "UTC" })
  return <>
    <div className="monitor" data-live={live && !paused}>
      <Plot events={events} index={index} until={elapsedEnd} scan={scan} seek={seek} />
      <section className="panel stream">
        <div className="row between"><h2>Live updates</h2>
          <RunStatus phase={state} />
        </div>
        <ol aria-live="polite" aria-relevant="additions text" aria-label="Recent review events">
          {events.slice(0, index + 1).slice(-4).reverse().map((event, i) =>
            <li key={events.indexOf(event)}>
              <span aria-hidden="true" className={"pin" + (i === 0 ? " latest" : "")} data-kind={event.kind}>
                {event.kind === "failed" ? <X size={11} /> : <Check size={11} />}
              </span>
              <button type="button" onClick={() => show(event.assignment)}>
                <span className="event-heading"><strong>{event.title}</strong><time className="mono" dateTime={new Date(event.at).toISOString()}>{utc(event.at)}</time></span>
                <span className="event-detail">{event.detail}</span>
              </button>
            </li>)}
        </ol>
      </section>
    </div>
    <div className="follow">
      <span title={scan.account.owner}>You · {date} · UTC</span>
      {index < last && <button type="button" onClick={() => seek(index + 1)}><SkipForward size={14} />Next event</button>}
      {live ? <button type="button" onClick={() => { setFrame(undefined); pause(!paused) }}>
        {paused ? <Play size={14} /> : <Pause size={14} />}{paused ? "Resume following" : "Pause following"}</button> :
        <button type="button" onClick={() => { if (!playing && index === last) setFrame(0); setPlaying(!playing) }}>
          {playing ? <Pause size={14} /> : <RotateCcw size={14} />}{playing ? "Pause replay" : index < last ? "Resume replay" : "Replay updates"}
        </button>}
      {frame !== undefined && !live && <button type="button" onClick={() => seek(last)}>Latest</button>}
    </div>
  </>
}
