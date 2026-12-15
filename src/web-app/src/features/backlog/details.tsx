import { useState } from "react"
import { Button } from "@epic/web-ui/components/button"
import type { Progress, View } from "./gateway"
import { scopeChanges, type Panel } from "./rows"

function Facts({ fields }: { fields: Record<string, string | undefined | null> }) {
  return <dl className="grid gap-3 text-sm sm:grid-cols-2">
    {Object.entries(fields).map(([name, value]) => value && <div key={name}>
      <dt className="text-xs font-medium text-muted-foreground">{name}</dt><dd className="whitespace-pre-wrap">{value}</dd>
    </div>)}
  </dl>
}

function Comparison({ data, id }: { data: View; id: string }) {
  const list = data.plan.baselines.map((b, i) => ({ ...b, i })).filter(b => b.milestoneId === id)
  const [index, setIndex] = useState(list.at(-1)?.i ?? -1)
  if (!list.length) return null
  const changes = scopeChanges(data, id, index)
  return <section className="space-y-3">
    <h3 className="font-semibold">Scope changes</h3>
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
  const { plan } = data
  const { id, kind } = panel
  const milestone = kind === "milestone" && plan.milestones.find(m => m.id === id)
  const gate = kind === "gate" && plan.gates.find(g => g.id === id)
  const test = kind === "test" && plan.tests.find(t => t.id === id)
  const item = kind === "item" && plan.items.find(i => i.id === id)
  const requirement = kind === "requirement" && data.requirements.find(r => r.id === id)
  const evidence = kind === "evidence" && plan.evidence.find(e => e.observation.id === id)
  const title = milestone ? milestone.title : gate ? gate.title : test ? test.title : item ? item.title : requirement ? requirement.description
    : evidence ? evidence.observation.summary : undefined
  const milestoneId = gate ? gate.milestoneId : milestone ? milestone.id : undefined
  const gateId = gate ? gate.id : undefined
  const review = milestoneId && data.readiness.find(r => r.milestoneId === milestoneId && r.gateId === (gateId ?? null))
  const checks = data.progress.filter(p => p.targetId === id && p.target.toLowerCase() === kind)
  const applicable = plan.gates.filter(g => g.requirements?.some(r => r.requirementId === id))
  function link(label: string, destination: Panel) {
    return <Button type="button" size="sm" variant="outline" className="h-auto max-w-full py-2 text-left whitespace-normal" onClick={() => open(destination)}>{label}</Button>
  }
  const action = (label: string, destination: Panel) => link(label, { ...destination, edit: true })
  function progress(p: Progress) {
    const history = plan.evidence.filter(({ observation: o }) => o.target === p.target && o.targetId === id && o.gateId === p.gateId)
    return <div key={p.gateId} className="space-y-3 rounded-lg border p-3">
      <div className="flex flex-wrap items-center justify-between gap-2">
        <strong>{p.gateId}</strong>{action("Record evidence", { kind: "evidence", target: p })}
      </div>
      <Facts fields={{ Implementation: p.implementation, Verification: p.verification }} />
      {history.length > 0 && <details>
        <summary className="cursor-pointer">Evidence history ({history.length})</summary>
        {history.reverse().map(e => <div key={e.observation.id} className="mt-2">
          {link(e.observation.result + " · " + e.observation.summary, { kind: "evidence", id: e.observation.id })}
        </div>)}
      </details>}
    </div>
  }
  return <div className="min-w-0 space-y-4 text-sm">
    <h2 className="text-lg font-semibold whitespace-pre-wrap">{title}</h2>
    <div className="flex flex-wrap gap-2">
      {!evidence && action("Edit", panel)}
      {milestone && action("New gate", { kind: "gate", milestoneId })}
      {milestone && action("Capture baseline", { kind: "baseline", milestoneId })}
      {gate && action("New test", { kind: "test", gateId: gate.id, milestoneId })}
      {gate && (data.requirements.length ? action("Link requirement", { kind: "mapping", gateId: gate.id }) : action("New requirement", { kind: "requirement" }))}
      {requirement && !!plan.gates.length && action("Link gate", { kind: "mapping", requirementId: id })}
      {requirement && !!data.scenarios.length && action("Manage scenarios", { kind: "scenario", requirementId: id })}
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
        {item.milestoneId && link(item.milestoneId, { kind: "milestone", id: item.milestoneId })}
        {item.gateId && link(item.gateId, { kind: "gate", id: item.gateId })}
        {item.requirementIds?.map(r => <span key={r}>{link(r, { kind: "requirement", id: r })}</span>)}
      </div>
    </>}
    {milestone && <Facts fields={{ Outcome: milestone.outcome, Owner: milestone.owner, Due: milestone.due, "Depends on": milestone.dependsOn?.join(", ") }} />}
    {gate && <Facts fields={{ "Gate criterion": gate.criterion, Owner: gate.owner, Milestone: gate.milestoneId, Acceptance: gate.required ? "Required" : "Optional" }} />}
    {test && <Facts fields={{ "Pass criteria": test.criterion, "Test code": test.code, Requirement: test.requirementId, Acceptance: test.required ? "Required" : "Optional" }} />}
    {evidence && <Facts fields={{ Stage: evidence.observation.stage, Target: evidence.observation.target + " · " + evidence.observation.targetId,
      Result: evidence.observation.result, Gate: evidence.observation.gateId, Source: evidence.observation.source, Environment: evidence.observation.environment,
      Revision: evidence.observation.revision, "Observed on": evidence.observation.observedOn, "Valid through": evidence.observation.expires,
      "Recorded by": evidence.actor, "Recorded at": new Date(evidence.recordedAt).toLocaleString() }} />}
    {review && <section className="space-y-2 rounded-lg bg-muted/60 p-4">
      <h3 className="font-semibold">Readiness · {review.state}</h3>
      <ul className="list-disc space-y-1 pl-4">{review.blockers.map((b, i) => <li key={i}>{b}</li>)}</ul>
      {plan.decisions.filter(d => d.milestoneId === milestoneId && d.gateId === (gateId ?? null)).reverse().map((d, i) =>
        <div key={i} className="border-t pt-2">
          <strong>{d.outcome}</strong> · {d.actor} · {new Date(d.recordedAt).toLocaleString()} {d.scope !== review.scope && "· Previous scope"}
          <p>{d.reason}</p>
        </div>)}
    </section>}
    {checks.map(progress)}
    {milestone && <>
      <h3 className="font-semibold">Gates</h3>
      {plan.gates.filter(g => g.milestoneId === id).map(g => <div key={g.id}>{link(g.id + " · " + g.title, { kind: "gate", id: g.id })}</div>)}
      <Comparison data={data} id={milestone.id} />
    </>}
    {gate && <>
      <h3 className="font-semibold">Supporting requirements</h3>
      {gate.requirements?.map(r => <div key={r.requirementId} className="space-y-2 rounded-lg border p-3">
        <div className="flex flex-wrap gap-2">{link(r.requirementId, { kind: "requirement", id: r.requirementId })}
          {action("Edit mapping", { kind: "mapping", gateId: gate.id, requirementId: r.requirementId })}</div>
        <p>{data.requirements.find(req => req.id === r.requirementId)?.description}</p>
        <Facts fields={{ Basis: r.basis, Coverage: r.required ? "Required" : "Supporting", Source: r.source, Rationale: r.rationale }} />
      </div>)}
      {plan.tests.filter(t => t.gateId === id).map(t => <div key={t.id}>{link("Test · " + t.title, { kind: "test", id: t.id })}</div>)}
    </>}
    {requirement && <>
      <h3 className="font-semibold">Related gates and business scenarios</h3>
      {applicable.map(g => <div key={g.id}>{link(g.id + " · " + g.title, { kind: "gate", id: g.id })}</div>)}
      {plan.scenarios.filter(s => s.requirementId === id).map(s => {
        const scenario = data.scenarios.find(c => s.domainId === c.domainId && s.scenarioId === c.scenarioId)
        return <p key={JSON.stringify([s.domainId, s.scenarioId])}>{scenario ? scenario.domainName + " / " + scenario.title : s.scenarioId + " (unavailable)"}</p>
      })}
      {!data.scenarios.length && <p className="text-muted-foreground">No Designer scenarios available in this workspace.</p>}
    </>}
    {plan.items.filter(i => (gate && i.gateId === id) || (milestone && i.milestoneId === id) || (requirement && i.requirementIds?.includes(requirement.id)))
      .map(i => <div key={i.id}>{link(i.state + " · " + i.title, { kind: "item", id: i.id })}</div>)}
  </div>
}
