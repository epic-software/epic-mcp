import { ChevronRight, Layers, ListChecks } from "lucide-react"
import { stripes } from "./status.tsx"
import { countStatus, statuses, type Row, type Tab } from "./rows.ts"

// The planning list's wave pattern stays decorative. Counts and percentages are also available as text.
function Lines() {
  return <svg className="pointer-events-none absolute inset-0 size-full text-primary/55" viewBox="0 0 640 190" preserveAspectRatio="none" fill="none" aria-hidden="true">
  <defs><linearGradient id="planningLines"><stop stopColor="currentColor" stopOpacity=".42"/><stop offset=".23" stopColor="currentColor" stopOpacity=".18"/><stop offset=".54" stopColor="currentColor" stopOpacity=".045"/><stop offset=".83" stopColor="currentColor" stopOpacity=".15"/><stop offset="1" stopColor="currentColor" stopOpacity=".48"/></linearGradient></defs>
  <g stroke="url(#planningLines)" strokeWidth=".85">
    <path d="M-90 95 C64 290 201 80 336 165 S530 184 690 48"/>
    <path d="M-90 100 C64 288.4 201 86 336 168 S530 179 690 52"/>
    <path d="M-90 105 C64 286.8 201 92 336 171 S530 174 690 56"/>
    <path d="M-90 110 C64 285.2 201 98 336 174 S530 169 690 60"/>
    <path d="M-90 115 C64 283.6 201 104 336 177 S530 164 690 64"/>
    <path d="M-90 120 C64 282 201 110 336 180 S530 159 690 68"/>
    <path d="M-90 125 C64 280.4 201 116 336 183 S530 154 690 72"/>
    <path d="M-90 130 C64 278.8 201 122 336 186 S530 149 690 76"/>
    <path d="M-90 135 C64 277.2 201 128 336 189 S530 144 690 80"/>
    <path d="M-90 140 C64 275.6 201 134 336 192 S530 139 690 84"/>
    <path d="M-90 145 C64 274 201 140 336 195 S530 134 690 88"/>
    <path d="M-90 150 C64 272.4 201 146 336 198 S530 129 690 92"/>
    <path d="M-90 155 C64 270.8 201 152 336 201 S530 124 690 96"/>
    <path d="M-90 160 C64 269.2 201 158 336 204 S530 119 690 100"/>
    <path d="M-90 165 C64 267.6 201 164 336 207 S530 114 690 104"/>
    <path d="M-90 170 C64 266 201 170 336 210 S530 109 690 108"/>
    <path d="M-90 175 C64 264.4 201 176 336 213 S530 104 690 112"/>
    <path d="M-90 180 C64 262.8 201 182 336 216 S530 99 690 116"/>
    <path d="M-90 185 C64 261.2 201 188 336 219 S530 94 690 120"/>
    <path d="M-90 190 C64 259.6 201 194 336 222 S530 89 690 124"/>
    <path d="M-90 195 C64 258 201 200 336 225 S530 84 690 128"/>
    <path d="M-90 200 C64 256.4 201 206 336 228 S530 79 690 132"/>
    <path d="M-90 205 C64 254.8 201 212 336 231 S530 74 690 136"/>
    <path d="M-90 210 C64 253.2 201 218 336 234 S530 69 690 140"/>
    <path d="M-90 215 C64 251.6 201 224 336 237 S530 64 690 144"/>
    <path d="M-90 220 C64 250 201 230 336 240 S530 59 690 148"/>
    <path d="M-90 225 C64 248.4 201 236 336 243 S530 54 690 152"/>
    <path d="M-90 230 C64 246.8 201 242 336 246 S530 49 690 156"/>
    <path d="M-90 235 C64 245.2 201 248 336 249 S530 44 690 160"/>
    <path d="M-90 240 C64 243.6 201 254 336 252 S530 39 690 164"/>
    <path d="M-90 245 C64 242 201 260 336 255 S530 34 690 168"/>
    <path d="M-90 250 C64 240.4 201 266 336 258 S530 29 690 172"/>
    <path d="M-90 255 C64 238.8 201 272 336 261 S530 24 690 176"/>
    <path d="M-90 260 C64 237.2 201 278 336 264 S530 19 690 180"/></g></svg>
}

const colors = ["var(--color-emerald-500)", "var(--color-amber-400)", "var(--color-rose-400)"]

export function Coverage({ results }: { results: string[] }) {
  const values = countStatus(results.map(status => ({ status })))
  return <div className="flex items-center gap-2 text-xs tabular-nums">
    <span className="flex h-2 w-24 overflow-hidden rounded-full bg-muted" aria-hidden>
      {statuses.map((status, i) => <span key={status} className={stripes[i]} style={{ flex: values[i] }} />)}
    </span>
    <span>{values[0]} / {results.length}<span className="sr-only"> verified</span></span>
  </div>
}

export function Summary({ rows, show }: { rows: Record<Tab, Row[]>; show: (tab: Tab, status?: string) => void }) {
  const counts = countStatus(rows.requirement)
  const total = rows.requirement.length
  return <section aria-label="Verification summary" className="grid gap-4 md:grid-cols-[1.14fr_1fr]">
    <div className="relative flex items-center justify-evenly gap-4 overflow-hidden rounded-xl border bg-accent px-4 py-5 text-accent-foreground shadow-xs sm:px-[6%]"
      style={{ backgroundImage: "radial-gradient(ellipse at 2% 110%,color-mix(in srgb,var(--primary) 16%,transparent),transparent 60%),linear-gradient(115deg,var(--accent),color-mix(in srgb,var(--accent) 55%,var(--card)))" }}>
      <Lines />
      <div className="relative aspect-square w-[34%] max-w-36 shrink-0">
        <svg viewBox="0 0 150 150" fill="none" aria-hidden className="size-full -rotate-90">
          <circle cx="75" cy="75" r="66" stroke="var(--primary)" strokeOpacity=".12" strokeWidth="12" />
          {statuses.map((status, i) => {
            const amount = 100 * counts[i] / (total || 1)
            const start = 100 * counts.slice(0, i).reduce((a, b) => a + b, 0) / (total || 1)
            return amount > 0 && <circle key={status} cx="75" cy="75" r="66" stroke={colors[i]} strokeWidth="12"
              pathLength="100" strokeDasharray={Math.max(amount * 0.8, amount - 0.6) + " 100"} strokeDashoffset={-start} />
          })}
        </svg>
        <div className="absolute inset-0 flex flex-col items-center justify-center">
          <strong className="text-2xl tracking-tight sm:text-4xl">{total}</strong>
          <span className="text-[10px] text-accent-foreground/80 sm:text-xs">Requirements</span>
        </div>
      </div>
      <div className="relative w-[56%] max-w-64 text-xs tabular-nums sm:text-sm">
        {statuses.map((status, i) => <button key={status} type="button" onClick={() => show("requirement", status)}
          className="flex w-full cursor-pointer items-center justify-between gap-1 border-b border-primary/15 py-3 last:border-none hover:bg-primary/10">
          <span className="flex items-center gap-2"><span className="size-2.5 rounded-full" style={{ background: colors[i] }} />{status}</span>
          <strong className="ml-auto sm:text-lg">{counts[i]}</strong>
          <span className="w-12 text-right text-accent-foreground/80 sm:w-16">{(100 * counts[i] / (total || 1)).toFixed(1)}%</span>
        </button>)}
      </div>
    </div>
    <div className="grid grid-rows-2 divide-y rounded-xl border bg-card px-5 shadow-xs">
      {(["gate", "test"] as const).map(tab => {
        const list = rows[tab]
        const counts = countStatus(list)
        const Icon = tab === "gate" ? Layers : ListChecks
        return <button key={tab} type="button" onClick={() => show(tab)}
          className="group flex cursor-pointer items-center gap-3 py-4 text-left sm:gap-4">
          <span className={tab === "gate" ? "rounded-xl bg-accent p-2.5 text-primary" : "rounded-xl bg-violet-500/10 p-2.5 text-violet-500"}><Icon className="size-5" aria-hidden /></span>
          <span className="min-w-0 flex-1 space-y-3">
            <span className="flex flex-wrap items-baseline justify-between gap-x-2 gap-y-1">
              <strong className="text-sm font-semibold group-hover:underline">{tab === "gate" ? "Milestone gates" : "Acceptance tests"}</strong>
              <span className="text-xs text-muted-foreground"><strong className="text-sm text-foreground">{counts[0]}</strong> of {list.length} verified</span>
            </span>
            <span className="flex h-2 gap-0.5 overflow-hidden rounded bg-muted" aria-hidden>
              {statuses.map((status, i) => counts[i] > 0 && <span key={status} className={stripes[i]}
                style={{ flex: counts[i], backgroundImage: list.length < 60 ? "linear-gradient(to left,var(--card) 2px,transparent 2px)" : undefined,
                  backgroundSize: (100 / counts[i]) + "% 100%" }} />)}
            </span>
          </span>
          <ChevronRight className="size-4 text-muted-foreground" aria-hidden />
        </button>
      })}
    </div>
  </section>
}
