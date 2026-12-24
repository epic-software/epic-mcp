import { useMemo, useState } from "react"
import { ArrowDown, ArrowUp, ArrowUpDown, ChevronLeft, ChevronRight, Download, Plus, Search } from "lucide-react"
import { Button } from "@epic/web-ui/components/button"
import { Input } from "@epic/web-ui/components/input"
import { Table, TableBody, TableCell, TableHead, TableHeader, TableRow } from "@epic/web-ui/components/table"
import { Tabs, TabsContent, TabsList, TabsTrigger } from "@epic/web-ui/components/tabs"
import { useWrites } from "../host.tsx"
import type { Mutation, View } from "./payloads.ts"
import { BacklogHeader } from "./backlog-header.tsx"
import { PlanningSheet } from "./planning-dialog.tsx"
import { bucket, planningRows, statuses, tabs, writeOf, type BacklogRecord, type Panel, type Row, type Tab } from "./rows.ts"
import { Status } from "./status.tsx"
import { Summary, Coverage } from "./summary.tsx"

const columns = {
  gate: ["Milestone gate", "Evidence", "Requirements", "Evidence summary"],
  requirement: ["Requirement", "Evidence", "Milestone gates", "Business scenarios"],
  test: ["Acceptance test", "Evidence", "Due at", "Pass criteria"],
  evidence: ["Implementation area", "Result", "Environment", "What was checked"],
  item: ["Follow-up item", "Status", "Planned for", "Owner and details"],
  milestone: ["Milestone", "Readiness", "Due date", "Review"],
}
const action = { milestone: "New milestone", gate: "New gate", requirement: "New requirement", test: "New test", evidence: "Record evidence", item: "New item" }
const selectClass = "h-9 max-w-full rounded-lg border border-input bg-background focus-visible:outline-2 focus-visible:outline-ring px-2 text-sm shadow-xs"

type Props = { select: (id: string) => void; record?: BacklogRecord; openRecord: (record?: BacklogRecord) => void; data: View; destination: string; pending: boolean; readsWordingFirst: boolean; save: (edit: Mutation, retry: boolean) => Promise<void>; reload: () => void }

export function Planner(props: Props) {
  const { data, destination, pending, record, openRecord } = props
  const mayPlan = useWrites("backlog")("change")
  const [tab, setTab] = useState<Tab>(data.plan.milestones.length ? "gate" : "item")
  const [milestone, setMilestone] = useState("")
  const [filter, setFilter] = useState("")
  const [workspaceScope, setWorkspaceScope] = useState(false)
  // The editor of a new record. An open record is a location instead, and takes the place of the editor.
  const [draft, setDraft] = useState<Panel>()
  if (record && draft) setDraft(undefined)
  const rows = useMemo(() => planningRows(data, milestone), [data, milestone])
  const listing = workspaceScope && tab === "requirement" && !milestone ? { ...rows, requirement: rows.workspaceRequirements } : rows
  const selected = data.plan.milestones.find(m => m.id === milestone)
  const review = data.readiness.find(r => !r.gateId && r.milestoneId === milestone)
  function show(next: Tab, status = "") {
    setTab(next)
    setFilter(status)
    setWorkspaceScope(false)
  }
  function create(kind: Tab) {
    setDraft({ kind, edit: true, milestoneId: milestone || undefined })
  }
  const empty = !data.plan.milestones.length && !data.plan.items.length && !rows.requirement.length
  const backlog = data.backlogs.find(b => b.id === data.backlogId)!
  return <>
    <div className="flex flex-wrap items-center justify-between gap-3">
      <BacklogHeader {...props} />
      <div className="flex min-w-0 flex-wrap gap-2">
        <select className={selectClass + " sm:max-w-72"} aria-label="Milestone scope" value={milestone}
          onChange={event => { setMilestone(event.target.value); show("gate") }}>
          <option value="">All milestones</option>
          {data.plan.milestones.map(m => <option key={m.id} value={m.id}>{m.title}</option>)}
        </select>
        {mayPlan && <>
          <Button variant="outline" disabled={pending} onClick={() => create("milestone")}><Plus aria-hidden />New milestone</Button>
          <Button disabled={pending} onClick={() => create("item")}><Plus aria-hidden />New proposal</Button>
        </>}
      </div>
    </div>
    {selected && review && <div className="flex flex-wrap items-center gap-3 rounded-xl border bg-muted/40 px-4 py-2 text-sm">
      <strong>{selected.title}</strong><Status value={review.state} />
      <span className="flex-1 text-muted-foreground">{review.blockers[0] ?? selected.outcome}{review.blockers.length > 1 && " +" + (review.blockers.length - 1)}</span>
      <Button variant="outline" size="sm" onClick={() => openRecord({ kind: "milestone", id: selected.id })}>Review milestone</Button>
    </div>}
    {!empty && <Summary rows={rows} show={show} />}
    {empty && <section className="rounded-xl border bg-accent p-6 text-accent-foreground">
      <h2 className="text-lg font-semibold tracking-tight">{mayPlan ? "What should we work on next?" : "Nothing is planned yet"}</h2>
      <p className="mt-2 max-w-xl text-sm leading-6 text-muted-foreground">{mayPlan
        ? "Capture an idea with just a title, or define a milestone and the conditions it must meet. Proposals stay in the inbox until you schedule them."
        : "The milestones, proposals and requirements of this backlog appear here."}</p>
    </section>}
    <Tabs value={tab} onValueChange={next => show(next as Tab)}>
      <TabsList aria-label="Backlog views" className="h-auto w-full flex-wrap justify-start gap-1 rounded-xl p-1.5">
        {(Object.keys(tabs) as Tab[]).map(key => <TabsTrigger key={key} value={key} className="flex-auto text-[13px]">
          {tabs[key]}<span className="rounded-md bg-muted px-1.5 text-xs tabular-nums">{listing[key].length}</span>
        </TabsTrigger>)}
      </TabsList>
      <TabsContent value={tab}>
        {tab === "requirement" && !milestone && <label className="mb-3 flex flex-wrap items-center gap-2 text-sm font-medium">
          <span>Show requirements</span>
          <select className={selectClass} value={workspaceScope ? "workspace" : "backlog"}
            onChange={event => { setWorkspaceScope(event.target.value === "workspace"); setFilter("") }}>
            <option value="backlog">This backlog ({rows.requirement.length})</option>
            <option value="workspace">Entire workspace ({rows.workspaceRequirements.length})</option>
          </select>
        </label>}
        <Listing key={tab + milestone + filter + workspaceScope} tab={tab} rows={listing} filter={filter} open={openRecord}
          pending={pending} create={create} clear={() => setFilter("")} />
      </TabsContent>
    </Tabs>
    <p className="text-xs leading-5 text-muted-foreground">Verification measures evidence. A milestone needs a separate decision on each required gate. Failed, stale and unchecked results count as open.</p>
    {(record || draft) && <PlanningSheet key={record ? "record" : "draft"} {...props} destination={destination + " · " + backlog.name} draft={draft}
      close={() => { setDraft(undefined); if (record) openRecord() }}
      saved={kind => { setDraft(undefined); if (record) openRecord(); setMilestone(""); show(kind); setWorkspaceScope(kind === "requirement"); props.reload() }} />}
  </>
}

function exportRows(tab: Tab, rows: Row[]) {
  const quote = (value: string) => '"' + (/^\s*[=+@-]/.test(value) ? "'" : "") + value.replaceAll('"', '""') + '"'
  const lines = [["ID", ...columns[tab]], ...rows.map(r => [r.id, ...values(r)])].map(row => row.map(quote).join(","))
  const url = URL.createObjectURL(new Blob(["\uFEFF", lines.join("\r\n")], { type: "text/csv;charset=utf-8" }))
  const link = document.createElement("a")
  link.href = url
  link.download = "backlog-" + tab + ".csv"
  link.click()
  setTimeout(() => URL.revokeObjectURL(url), 1000)
}

function values(row: Row) { return [row.title, row.status, row.related, row.detail] }

function Listing({ tab, rows, filter, open, create, clear, pending }: {
  tab: Tab; rows: Record<Tab, Row[]>; filter: string; open: (record: BacklogRecord) => void; create: (tab: Tab) => void; clear: () => void; pending: boolean
}) {
  const may = useWrites("backlog")
  const [query, setQuery] = useState("")
  const [status, setStatus] = useState(filter)
  const [facet, setFacet] = useState("")
  const [sort, setSort] = useState({ column: -1, direction: 1 })
  const [page, setPage] = useState(0)
  const list = rows[tab]
  const coverage = tab === "requirement" || tab === "gate" || tab === "test"
  const byGate = tab === "test" || tab === "requirement" || tab === "evidence"
  const choices = byGate ? rows.gate.map(g => g.id) : [...new Set(list.map(r => r.category).filter((v): v is string => !!v))]
  const matches = list.filter(row => (!status || (coverage ? bucket(row.status) : row.status) === status)
    && (!facet || (byGate ? row.gates.includes(facet) : row.category === facet))
    && [row.id, ...values(row), row.owner, row.subtitle, row.category].join(" ").toLowerCase().includes(query.trim().toLowerCase()))
  if (sort.column >= 0) matches.sort((a, b) => sort.direction * values(a)[sort.column].localeCompare(values(b)[sort.column], undefined, { numeric: true }))
  const pages = Math.max(1, Math.ceil(matches.length / 10))
  const current = Math.min(page, pages - 1)
  const needsMilestone = tab === "gate" && !rows.milestone.length
  const needsGate = (tab === "test" || tab === "evidence") && !rows.gate.length
  const next = needsMilestone || (needsGate && !rows.milestone.length) ? "milestone" : needsGate ? "gate" : tab
  return <section className="overflow-hidden rounded-xl border bg-card shadow-xs" aria-label={tabs[tab]}>
    <div className="flex flex-wrap items-center gap-2 p-3 sm:p-4">
      <label className="relative min-w-40 flex-1 text-sm font-normal">
        <Search aria-hidden className="absolute top-2.5 left-3 size-4 text-muted-foreground" />
        <Input type="search" aria-label={"Search " + tabs[tab]} placeholder={"Search " + tabs[tab].toLowerCase()} className="pl-9"
          value={query} onChange={e => { setQuery(e.target.value); setPage(0) }} />
      </label>
      <select className={selectClass} aria-label="Filter by status" value={status} onChange={e => { setStatus(e.target.value); setPage(0) }}>
        <option value="">All statuses</option>
        {(coverage ? statuses : [...new Set(list.map(r => r.status))]).map(s => <option key={s}>{s}</option>)}
      </select>
      {!!choices.length && <select className={selectClass + " sm:max-w-48"} aria-label="Filter by group" value={facet} onChange={e => { setFacet(e.target.value); setPage(0) }}>
        <option value="">{byGate ? "All gates" : tab === "gate" ? "All decisions" : "All types"}</option>
        {choices.map(c => <option key={c}>{c}</option>)}
      </select>}
      {(query || status || facet) && <Button variant="ghost" onClick={() => { setQuery(""); setStatus(""); setFacet(""); setPage(0); clear() }}>Clear</Button>}
      <Button variant="outline" size="icon" aria-label="Export filtered CSV" disabled={!matches.length} onClick={() => exportRows(tab, matches)}><Download aria-hidden /></Button>
      {next !== "milestone" && may(writeOf(next)) && <Button variant="outline" disabled={pending} onClick={() => create(next)}><Plus aria-hidden />{action[next]}</Button>}
    </div>
    <Table className="min-w-[700px] table-fixed">
      <TableHeader className="bg-muted/50"><TableRow>{columns[tab].map((title, index) => {
        const Icon = index !== sort.column ? ArrowUpDown : sort.direction === 1 ? ArrowUp : ArrowDown
        return <TableHead key={title} className={["w-[30%]", "w-[16%]", "w-[21%]", "w-[33%]"][index] + " px-4 text-xs"}
          aria-sort={index !== sort.column ? "none" : sort.direction === 1 ? "ascending" : "descending"}>
          <button type="button" className="flex cursor-pointer items-center gap-1" onClick={() => {
            setSort({ column: index, direction: index === sort.column ? -sort.direction : 1 }); setPage(0)
          }}>{title}<Icon aria-hidden className="size-3 text-muted-foreground" /></button>
        </TableHead>
      })}</TableRow></TableHeader>
      <TableBody>{matches.slice(current * 10, current * 10 + 10).map(row => {
        const inspect = () => open({ kind: tab, id: row.id })
        return <TableRow key={row.id} className="cursor-pointer [&_td]:px-4 [&_td]:py-4 [&_td]:text-[0.8125rem] [&_td]:leading-normal [&_td]:wrap-anywhere [&_td]:whitespace-normal" onClick={event => {
          event.currentTarget.querySelector("button")?.focus({ preventScroll: true })
          inspect()
        }}>
          <TableCell><button type="button" onClick={e => { e.stopPropagation(); inspect() }} className="block cursor-pointer text-left hover:underline">
            <span className="backlog-id mb-0.5 block">{row.id}</span>
            <strong className="line-clamp-2 font-semibold">{row.title}</strong>
            <span className="text-xs text-muted-foreground">{row.subtitle}</span>
          </button></TableCell>
          <TableCell><Status value={row.status} />{tab === "gate" && <div className="mt-1 text-xs text-muted-foreground">{row.category}</div>}</TableCell>
          <TableCell>{tab === "gate" ? <Coverage results={row.coverage ?? []} /> : row.related}</TableCell>
          <TableCell><span className="flex items-center justify-between gap-2 text-muted-foreground">
            <span className="line-clamp-3">{row.detail || "—"}</span><ChevronRight aria-hidden className="size-4 shrink-0" />
          </span></TableCell>
        </TableRow>
      })}</TableBody>
    </Table>
    {!matches.length && <p role="status" className="p-8 text-center text-sm text-muted-foreground">
      {list.length ? "No matching results." : needsMilestone && may("change") ? "Create a milestone before defining its gates."
        : needsGate && may("change") ? "Define a gate to schedule tests and record evidence." : "No " + tabs[tab].toLowerCase() + " in this scope yet."}
    </p>}
    <div className="flex items-center justify-between border-t px-4 py-2 text-xs text-muted-foreground">
      <span>{matches.length} of {list.length} records</span>
      <div className="flex items-center gap-2">
        <Button variant="ghost" size="icon-sm" aria-label="Previous page" disabled={!current} onClick={() => setPage(current - 1)}><ChevronLeft /></Button>
        {current + 1} / {pages}
        <Button variant="ghost" size="icon-sm" aria-label="Next page" disabled={current + 1 === pages} onClick={() => setPage(current + 1)}><ChevronRight /></Button>
      </div>
    </div>
  </section>
}
