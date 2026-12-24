import type { View, Progress } from "./payloads.ts"

export const tabs = {
  gate: "Milestone gates", requirement: "Requirements", test: "Acceptance tests",
  evidence: "Implementation", item: "Follow-up", milestone: "Milestones",
} as const
export type Tab = keyof typeof tabs

/** One record of a plan, by the list that holds it and its ID there. */
export interface BacklogRecord {
  kind: Tab
  id: string
}

/** Reads the kind of a record from outside, such as from an address. */
export function isRecordKind(value: unknown): value is Tab {
  return typeof value === "string" && Object.hasOwn(tabs, value)
}
export const statuses = ["Verified", "Partial", "Open"] as const
export type Row = {
  id: string
  title: string
  status: string
  related: string
  detail: string
  gates: string[]
  coverage?: string[]
  subtitle?: string
  category?: string
  owner?: string | null
  priority?: string
}

export type Panel = {
  kind: Tab | "decision" | "baseline" | "scenario" | "mapping"
  id?: string
  edit?: boolean
  milestoneId?: string
  gateId?: string
  requirementId?: string
  target?: Pick<Progress, "gateId" | "target" | "targetId">
  title?: string
}

/** The write that the editor of a panel ends in. */
export function writeOf(kind: Panel["kind"]) {
  return kind === "requirement" ? "saveRequirement" : kind === "decision" ? "decide" : "change"
}

export function countStatus(rows: { status: string }[]) {
  return statuses.map(status => rows.filter(row => bucket(row.status) === status).length)
}

export function bucket(status: string) {
  return status === "Verified" || status === "Partial" ? status : "Open"
}

// A requirement can be verified at one gate and still be due at another. Count it once within the selected scope.
export function combined(checks: Progress[]) {
  if (!checks.length) return "Open"
  const first = checks[0].verification
  if (checks.every(row => row.verification === first)) return first
  if (checks.some(row => row.verification === "Failed")) return "Failed"
  if (checks.some(row => row.verification === "Stale")) return "Stale"
  return "Partial"
}

export function planningRows(data: View, milestone: string): Record<Tab, Row[]> & { workspaceRequirements: Row[] } {
  const { plan, progress, readiness } = data
  const gates = plan.gates.filter(g => !milestone || g.milestoneId === milestone)
  const ids = new Set(gates.map(g => g.id))
  const latest = new Map<string, string>()
  for (const { observation: o } of plan.evidence) {
    if (o.stage === "Verification" && o.target === "Gate") latest.set(o.gateId, o.summary)
  }
  const names = new Map(plan.milestones.map(m => [m.id, m.title]))
  const scoped = progress.filter(p => ids.has(p.gateId))
  const linked = new Set([...plan.items.flatMap(item => item.requirementIds ?? []), ...plan.scenarios.map(link => link.requirementId)])
  const workspaceRequirements = data.requirements.flatMap(r => {
    const checks = scoped.filter(p => p.target === "Requirement" && p.targetId === r.id)
    if (milestone && !checks.length) return []
    const links = plan.scenarios.filter(s => s.requirementId === r.id)
    const scenarios = links.map(s => data.scenarios.find(c => s.domainId === c.domainId && s.scenarioId === c.scenarioId)?.title ?? s.scenarioId)
    return [{ id: r.id, title: r.description, status: combined(checks), gates: checks.map(p => p.gateId),
      related: checks.map(p => p.gateId).join(", ") || "Unassigned", detail: scenarios.join(", ") || "No scenario linked" }]
  })
  return {
    milestone: plan.milestones.map(m => {
      const assessment = readiness.find(r => !r.gateId && r.milestoneId === m.id)
      return { id: m.id, title: m.title, status: assessment?.state ?? "Blocked", owner: m.owner,
        subtitle: m.outcome ?? undefined, related: m.due ?? "Unscheduled", detail: assessment?.blockers.join(" · ") || m.outcome || "Review scope",
        gates: plan.gates.filter(g => g.milestoneId === m.id).map(g => g.id) }
    }),
    gate: gates.map(g => ({
      id: g.id, title: g.title, owner: g.owner, gates: [g.id], subtitle: names.get(g.milestoneId), category: readiness.find(r => r.gateId === g.id)?.state,
      status: scoped.find(p => p.target === "Gate" && p.targetId === g.id)?.verification ?? "Open",
      coverage: scoped.filter(p => p.gateId === g.id && p.target === "Requirement").map(p => p.verification),
      related: (g.requirements?.length ?? 0) + " requirements", detail: latest.get(g.id) ?? g.criterion,
    })),
    workspaceRequirements,
    requirement: workspaceRequirements.filter(r => r.gates.length || linked.has(r.id)),
    test: plan.tests.filter(t => ids.has(t.gateId)).map(t => ({
      id: t.id, title: t.title, subtitle: t.code ?? t.requirementId ?? undefined, gates: [t.gateId],
      status: scoped.find(p => p.target === "Test" && p.targetId === t.id)?.verification ?? "Open",
      related: t.gateId, detail: t.criterion, category: t.required ? "Required" : "Optional",
    })),
    evidence: plan.evidence.filter(e => ids.has(e.observation.gateId)).reverse().map(({ observation: o, actor }) => ({
      id: o.id, title: o.target + " · " + o.targetId, subtitle: o.stage, status: o.result, gates: [o.gateId],
      related: o.environment, detail: o.summary, category: o.stage, owner: actor,
    })),
    item: plan.items.filter(i => !milestone || i.milestoneId === milestone).map(i => ({
      id: i.id, title: i.title, subtitle: [i.kind, i.priority, i.blocking && "Blocking"].filter(Boolean).join(" · "),
      category: i.kind, priority: i.priority, owner: i.owner, gates: i.gateId ? [i.gateId] : [], status: i.state,
      related: i.gateId ?? names.get(i.milestoneId ?? "") ?? "Inbox",
      detail: [i.owner, i.due, i.description, i.acceptance, i.source, ...(i.requirementIds ?? [])].filter(Boolean).join(" · "),
    })),
  }
}

export function scopeChanges(data: View, milestoneId: string, index: number) {
  const baseline = data.plan.baselines[index]
  const current = data.currentScope.find(s => s.milestoneId === milestoneId)
  if (!baseline || baseline.milestoneId !== milestoneId || !current) return []
  const before = new Map(baseline.scope.map(o => [o.key, o.text]))
  const after = new Map(current.scope.map(o => [o.key, o.text]))
  return [...new Set([...before.keys(), ...after.keys()])].filter(key => before.get(key) !== after.get(key)).map(key => ({
    key, from: before.get(key), to: after.get(key), kind: !before.has(key) ? "Added" : !after.has(key) ? "Removed" : "Changed",
  }))
}
