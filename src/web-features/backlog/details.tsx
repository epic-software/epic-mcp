import { ChevronRight } from "lucide-react"
import { useState } from "react"
import { Button } from "@epic/web-ui/components/button"
import { useWrites } from "../host.tsx"
import type { Progress, View } from "./payloads.ts"
import { combined, countStatus, scopeChanges, statuses, writeOf, type Panel } from "./rows.ts"
import { Status, stripes } from "./status.tsx"

function Facts({ fields }: { fields: Record<string, string | undefined | null> }) {
  return <dl className="grid gap-3 text-sm sm:grid-cols-2">
    {Object.entries(fields).map(([name, value]) => value && <div key={name}>
      <dt className="text-xs font-medium text-muted-foreground">{name}</dt><dd className="backlog-copy">{value}</dd>
    </div>)}
  </dl>
}

function Comparison({ data, id }: { data: View; id: string }) {
  const list = data.plan.baselines.map((b, i) => ({ ...b, i })).filter(b => b.milestoneId === id)
  const [index, setIndex] = useState(list.at(-1)?.i ?? -1)
  if (!list.length) return null
  const changes = scopeChanges(data, id, index)
  return <section className="space-y-3">
    <h3>Scope changes</h3>
    <select aria-label="Compare baseline" value={index} onChange={e => setIndex(Number(e.target.value))}
      className="h-9 w-full rounded-md border bg-background px-2">
      {list.map(b => <option key={b.i} value={b.i}>{b.name} · {b.actor} · {new Date(b.recordedAt).toLocaleString()}</option>)}
    </select>
    {!changes.length && <p>No changes since this baseline.</p>}
    {changes.map(c => <details key={c.key} className="rounded-md border p-3">
      <summary className="cursor-pointer">{c.kind} · {c.key}</summary>
      <Facts fields={{ Before: c.from, Now: c.to }} />
    </details>)}
  </section>
}

export function Details({ data, panel, open }: { data: View; panel: Panel; open: (p: Panel) => void }) {
  const may = useWrites("backlog")
  const { plan } = data
  const { id, kind } = panel
  const milestone = kind === "milestone" && plan.milestones.find(m => m.id === id)
  const gate = kind === "gate" && plan.gates.find(g => g.id === id)
  const test = kind === "test" && plan.tests.find(t => t.id === id)
  const item = kind === "item" && plan.items.find(i => i.id === id)
  const requirement = kind === "requirement" && data.requirements.find(r => r.id === id)
  const evidence = kind === "evidence" && plan.evidence.find(e => e.observation.id === id)
  if (!milestone && !gate && !test && !item && !requirement && !evidence)
    return <p role="status" className="text-sm">This backlog has no record {id}. It may be in another backlog.</p>
  const criterion = gate ? gate.criterion : test ? test.criterion : evidence ? evidence.observation.summary : undefined
  const title = milestone ? milestone.title : gate ? gate.title : test ? test.title : item ? item.title : requirement ? requirement.description
    : evidence ? evidence.observation.stage + " evidence" : undefined
  const milestoneId = gate ? gate.milestoneId : milestone ? milestone.id : undefined
  const gateId = gate ? gate.id : undefined
  const review = milestoneId !== undefined ? data.readiness.find(r => r.milestoneId === milestoneId && r.gateId === (gateId ?? null)) : undefined
  const checks = data.progress.filter(p => p.targetId === id && p.target.toLowerCase() === kind)
  const applicable = plan.gates.filter(g => g.requirements?.some(r => r.requirementId === id))
  const relatedItems = plan.items.filter(i => (gate && i.gateId === id) || (milestone && i.milestoneId === id) || (requirement && i.requirementIds?.includes(requirement.id)))
  const acceptance = plan.tests.filter(t => (gate && t.gateId === gate.id) || (requirement && t.requirementId === requirement.id))
  const supporting = gate ? data.progress.filter(p => p.gateId === gate.id && p.target === "Requirement") : []
  const counts = countStatus(supporting.map(p => ({ status: p.verification })))
  const status = item ? item.state : evidence ? evidence.observation.result : milestone ? review?.state : combined(checks)

  function link(label: string, destination: Panel, result?: string) {
    const observation = destination.kind === "evidence"
    return <button type="button" className="group grid w-full cursor-pointer grid-cols-[minmax(0,1fr)_auto_auto] items-center gap-x-2.5 gap-y-1.5 border-t py-3 text-left text-[0.8125rem] leading-normal hover:text-primary"
      data-backlog-link={JSON.stringify(destination)} onClick={() => open(destination)}>
      <span className="min-w-0 flex-1">
        <span className="backlog-id block">{destination.id}</span>
        {!observation && <span className="mt-0.5 block font-semibold">{label}</span>}
      </span>
      {result && <Status value={result} />}
      <ChevronRight className="col-start-3 size-4 text-muted-foreground" aria-hidden />
      {observation && <span className="backlog-copy col-span-full group-hover:text-primary">{label}</span>}
    </button>
  }
  /** Opens an editor, when the shell takes what it saves. Every control of the sheet that leads to a write is one of these. */
  function action(label: string, destination: Panel) {
    return may(writeOf(destination.kind)) && <Button type="button" size="sm" variant="outline" className="h-auto max-w-full rounded-2xl py-2 text-left text-[0.8125rem] leading-normal font-semibold whitespace-normal"
      data-backlog-link={JSON.stringify(destination)} onClick={() => open({ ...destination, edit: true })}>{label}</Button>
  }
  function progress(p: Progress) {
    const history = plan.evidence.filter(({ observation: o }) => o.target === p.target && o.targetId === id && o.gateId === p.gateId)
    return <section key={p.gateId} className="space-y-2">
      {checks.length > 1 && <div className="flex flex-wrap items-center justify-between gap-2">
        <h3>Evidence · {p.gateId}</h3>
        {action("Record evidence", { kind: "evidence", target: p })}
      </div>}
      {!history.length && <p className="text-muted-foreground">No evidence recorded.</p>}
      {(["Verification", "Implementation"] as const).map(stage => {
        const records = history.filter(e => e.observation.stage === stage).reverse()
        const latest = records[0]?.observation
        if (!latest) return null
        return <div key={stage}>
          <div className="mb-1 flex flex-wrap items-baseline gap-x-2"><h3>{stage} evidence</h3>
            <span className="text-xs text-muted-foreground">{latest.environment}</span>
          </div>
          {link(latest.summary, { kind: "evidence", id: latest.id }, stage === "Verification" ? p.verification : p.implementation)}
          {records.length > 1 && <details>
            <summary className="cursor-pointer">Earlier {stage.toLowerCase()} ({records.length - 1})</summary>
            {records.slice(1).map(({ observation: o }) => <div key={o.id}>{link(o.summary, { kind: "evidence", id: o.id }, o.result)}</div>)}
          </details>}
        </div>
      })}
    </section>
  }
  return <div className="min-w-0 space-y-6 text-sm leading-normal">
    <div>
      <div className="flex flex-wrap items-center gap-2">
        {status && <Status value={status} />}
        <span className="backlog-id">{id}</span>
      </div>
      <h2 className="mt-3.5 whitespace-pre-wrap">{title}</h2>
      {criterion && <p className="backlog-copy mt-[0.5625rem]">{criterion}</p>}
    </div>
    <div className="flex flex-wrap gap-2 empty:hidden">
      {!evidence && action("Edit", panel)}
      {milestone && action("New gate", { kind: "gate", milestoneId })}
      {milestone && action("Capture baseline", { kind: "baseline", milestoneId })}
      {gate && action("New test", { kind: "test", gateId: gate.id, milestoneId })}
      {gate && (data.requirements.length ? action("Link requirement", { kind: "mapping", gateId: gate.id }) : action("New requirement", { kind: "requirement" }))}
      {requirement && !!plan.gates.length && action("Link gate", { kind: "mapping", requirementId: id })}
      {requirement && !!data.scenarios.length && action("Manage scenarios", { kind: "scenario", requirementId: id })}
      {checks.length === 1 && action("Record evidence", { kind: "evidence", target: checks[0] })}
      {review && action("Record decision", { kind: "decision", milestoneId, gateId })}
      {!item && !evidence && action("Create follow-up", { kind: "item", title: "Follow up on " + id, milestoneId: milestoneId ??
        (test ? plan.gates.find(g => g.id === test.gateId)?.milestoneId : undefined), gateId: gateId ?? (test ? test.gateId : undefined),
        requirementId: requirement ? requirement.id : test ? test.requirementId ?? undefined : undefined })}
    </div>
    {item && <>
      <Facts fields={{ Status: item.state, Type: item.kind, Priority: item.priority, Owner: item.owner, Due: item.due,
        Description: item.description, "Acceptance criteria": item.acceptance, Prerequisite: item.prerequisite, Source: item.source,
        "Depends on": item.dependsOn?.join(", "), "Superseded by": item.supersededBy, Blocking: item.blocking ? "Yes" : "No" }} />
      <div className="flex flex-wrap gap-2">
        {item.milestoneId && link(plan.milestones.find(m => m.id === item.milestoneId)?.title ?? item.milestoneId, { kind: "milestone", id: item.milestoneId })}
        {item.gateId && link(plan.gates.find(g => g.id === item.gateId)?.title ?? item.gateId, { kind: "gate", id: item.gateId })}
        {item.requirementIds?.map(r => <span key={r}>{link(data.requirements.find(q => q.id === r)?.description ?? r, { kind: "requirement", id: r })}</span>)}
      </div>
    </>}
    {milestone && <Facts fields={{ Outcome: milestone.outcome, Owner: milestone.owner, Due: milestone.due, "Depends on": milestone.dependsOn?.join(", ") }} />}
    {gate && <Facts fields={{ Owner: gate.owner, Milestone: gate.milestoneId, Acceptance: gate.required ? "Required" : "Optional" }} />}
    {test && <Facts fields={{ "Test code": test.code, Requirement: test.requirementId, Acceptance: test.required ? "Required" : "Optional" }} />}
    {evidence && <Facts fields={{ Stage: evidence.observation.stage, Target: evidence.observation.target + " · " + evidence.observation.targetId,
      Result: evidence.observation.result, Gate: evidence.observation.gateId, Source: evidence.observation.source, Environment: evidence.observation.environment,
      Revision: evidence.observation.revision, "Observed on": evidence.observation.observedOn, "Valid through": evidence.observation.expires,
      "Recorded by": evidence.actor, "Recorded at": new Date(evidence.recordedAt).toLocaleString() }} />}
    {checks.map(progress)}
    {review && <section className="space-y-2 rounded-lg bg-muted/60 p-4">
      <h3>Readiness · {review.state}</h3>
      <ul className="backlog-copy list-disc space-y-1 pl-4">{review.blockers.map((b, i) => <li key={i}>{b}</li>)}</ul>
      {plan.decisions.filter(d => d.milestoneId === milestoneId && d.gateId === (gateId ?? null)).reverse().map((d, i) =>
        <div key={i} className="border-t pt-2">
          <strong>{d.outcome}</strong> · {d.actor} · {new Date(d.recordedAt).toLocaleString()} {d.scope !== review.scope && "· Previous scope"}
          <p>{d.reason}</p>
        </div>)}
    </section>}
    {milestone && <>
      <h3>Gates</h3>
      {plan.gates.filter(g => g.milestoneId === id).map(g => <div key={g.id}>{link(g.title, { kind: "gate", id: g.id })}</div>)}
      <Comparison data={data} id={milestone.id} />
    </>}
    {acceptance.length > 0 && <section>
      <h3 className="mb-2">Acceptance tests</h3>
      {acceptance.map(t => <div key={t.id}>{link(t.title, { kind: "test", id: t.id },
        data.progress.find(p => p.target === "Test" && p.targetId === t.id)?.verification)}</div>)}
    </section>}
    {gate && <section>
      <h3>Supporting requirements ({gate.requirements?.length ?? 0})</h3>
      <div className="my-3 flex flex-wrap gap-4 text-[13px]">
        {statuses.map((value, i) => <span className="flex items-center gap-1.5" key={value}>
          <span className={stripes[i] + " size-2 rounded-full"} />{counts[i]} {value.toLowerCase()}
        </span>)}
      </div>
      {gate.requirements?.map(r => <div key={r.requirementId}>
        {link(data.requirements.find(req => req.id === r.requirementId)?.description ?? r.requirementId,
          { kind: "requirement", id: r.requirementId }, supporting.find(p => p.targetId === r.requirementId)?.verification)}
        <details className="mb-3 space-y-3">
          <summary className="cursor-pointer text-xs text-muted-foreground">
            {r.basis} · {r.required ? "Required" : "Supporting"} · Mapping details
          </summary>
          <Facts fields={{ Source: r.source, Rationale: r.rationale }} />
          {action("Edit mapping", { kind: "mapping", gateId: gate.id, requirementId: r.requirementId })}
        </details>
      </div>)}
    </section>}
    {requirement && <>
      <h3>Related gates and business scenarios</h3>
      {applicable.map(g => <div key={g.id}>{link(g.title, { kind: "gate", id: g.id })}</div>)}
      {plan.scenarios.filter(s => s.requirementId === id).map(s => {
        const scenario = data.scenarios.find(c => s.domainId === c.domainId && s.scenarioId === c.scenarioId)
        return <p key={JSON.stringify([s.domainId, s.scenarioId])}>{scenario ? scenario.domainName + " / " + scenario.title : s.scenarioId + " (unavailable)"}</p>
      })}
      {!data.scenarios.length && <p className="text-muted-foreground">No Designer scenarios available in this workspace.</p>}
    </>}
    {relatedItems.length > 0 && <section><h3 className="mb-2">Follow-up</h3>
      {relatedItems.map(i => <div key={i.id}>{link(i.title, { kind: "item", id: i.id }, i.state)}</div>)}
    </section>}
  </div>
}
