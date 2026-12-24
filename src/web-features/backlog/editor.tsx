import { useState } from "react"
import { Input } from "@epic/web-ui/components/input"
import { Textarea } from "@epic/web-ui/components/textarea"
import { Label } from "@epic/web-ui/components/label"
import type { Gate, Mutation, View } from "./payloads.ts"
import type { Panel, Tab } from "./rows.ts"

type Named = { id: string; title: string }
type Options = readonly (Named | string)[]
const choices = ["Proposal", "Work", "Action", "Question", "Commitment", "Finding"]
const states = ["Proposed", "Considering", "Planned", "In progress", "Completed", "Deferred", "Rejected", "Superseded"]
const basics = ["Explicit", "Team mapping", "Derived", "Assumption", "Proposed"]
const resultChoices = { Implementation: ["Implemented", "Partial", "Absent"], Verification: ["Verified", "Partial", "Failed", "Open"] }
const selectClass = "h-9 w-full min-w-0 rounded-lg border border-input bg-background focus-visible:outline-2 focus-visible:outline-ring px-2 text-sm"

function Field({ name, label, initial, required, area, date, locked }: {
  name: string; label: string; initial?: string | null; required?: boolean; area?: boolean; date?: boolean; locked?: boolean
}) {
  const props = { name, id: "field-" + name, defaultValue: initial ?? "", required, readOnly: locked }
  return <div className="min-w-0 space-y-2"><Label htmlFor={props.id}>{label}{required && " *"}</Label>
    {area ? <Textarea {...props} maxLength={4000} /> : <Input {...props} type={date ? "date" : "text"} maxLength={name === "id" ? 200 : undefined} />}
  </div>
}

function Choice({ name, label, initial, required, options, change, locked }: {
  name: string; label: string; initial?: string | null; required?: boolean; options: Options; change?: (v: string) => void; locked?: boolean
}) {
  return <div className="min-w-0 space-y-2"><Label htmlFor={"field-" + name}>{label}{required && " *"}</Label>
    <select name={name} id={"field-" + name} required={required} className={selectClass} value={change ? initial ?? "" : undefined}
      defaultValue={change ? undefined : initial ?? ""} onChange={event => change?.(event.target.value)}>
      {!locked && <option value="">{required ? "Select…" : "None"}</option>}
      {options.map(o => typeof o === "string" ? <option key={o}>{o}</option> : (!locked || o.id === initial) &&
        <option key={o.id} value={o.id}>{o.id} · {o.title}</option>)}
    </select>
  </div>
}

function Check({ name, label, initial }: { name: string; label: string; initial?: boolean }) {
  return <label className="flex items-start gap-2 text-sm font-medium"><input type="checkbox" className="mt-1 shrink-0" name={name} defaultChecked={initial} />{label}</label>
}

function Checks({ options, label, name, initial }: { options: Named[]; label: string; name: string; initial?: string[] | null }) {
  if (!options.length) return null
  return <fieldset className="max-h-44 space-y-2 overflow-auto rounded-lg border p-3">
    <legend className="px-1 text-sm font-medium">{label}</legend>
    {options.map(o => <label key={o.id} className="flex items-start gap-2 text-sm font-medium">
      <input type="checkbox" name={name} value={o.id} className="mt-1 shrink-0" defaultChecked={initial?.includes(o.id)} />
      <span>{o.id} · {o.title}</span>
    </label>)}
  </fieldset>
}

const pair = "grid gap-4 sm:grid-cols-2"
const byId = <T extends Named>(items: T[], id?: string) => items.find(i => i.id === id)
const obligations = (data: View, gateId: string) => data.progress.filter(p => p.gateId === gateId)
const scenarioOptions = (data: View) => data.scenarios.map((s, i) => ({ id: String(i + 1), title: s.domainName + " / " + s.title }))
const mappings = (gate?: Gate) => gate?.requirements ?? []

export function Editor({ panel, data }: { panel: Panel; data: View }) {
  const { kind, id } = panel
  const { plan } = data
  const item = kind === "item" ? byId(plan.items, id) : undefined
  const test = kind === "test" ? byId(plan.tests, id) : undefined
  const gate = kind === "gate" ? byId(plan.gates, id) : undefined
  const milestone = kind === "milestone" ? byId(plan.milestones, id) : undefined
  const [milestoneId, setMilestone] = useState(item?.milestoneId ?? gate?.milestoneId ?? panel.milestoneId ?? "")
  const [gateId, setGate] = useState(item?.gateId ?? test?.gateId ?? panel.gateId ?? panel.target?.gateId ?? "")
  const [state, setState] = useState(item?.state ?? "Proposed")
  const [stage, setStage] = useState<keyof typeof resultChoices>("Verification")
  const chosen = byId(plan.gates, gateId)
  const mapping = mappings(chosen).find(m => m.requirementId === panel.requirementId)
  const [basis, setBasis] = useState(mapping?.basis ?? "Team mapping")
  const requirements = data.requirements.map(r => ({ id: r.id, title: r.description }))
  const gates = plan.gates.filter(g => !milestoneId || g.milestoneId === milestoneId)
  const milestoneField = <Choice name="milestoneId" label="Milestone" options={plan.milestones} required={kind === "gate"}
    initial={milestoneId} locked={!!gate} change={value => { setMilestone(value); setGate("") }} />
  const gateField = <Choice name="gateId" label="Milestone gate" options={gates} required={kind !== "item"}
    initial={gateId} locked={!!test || !!panel.target || !!panel.gateId && kind === "mapping"} change={setGate} />
  const header = <>
    <Field name="title" label="Title" initial={item?.title ?? gate?.title ?? test?.title ?? milestone?.title ?? panel.title} required />
    <Field name="id" label={id ? "ID" : "ID (generated if blank)"} initial={id} locked={!!id} />
  </>
  switch (kind) {
    case "item": return <>
      {header}
      <div className={pair}><Choice name="kind" label="Type" options={choices} initial={item?.kind ?? (panel.title ? "Action" : "Proposal")} required />
        <Choice name="state" label="Status" options={states} initial={state} change={setState} required /></div>
      {state === "Superseded" && <Choice name="supersededBy" label="Replacement" options={plan.items.filter(i => i.id !== id)} initial={item?.supersededBy} required />}
      <Field name="description" label="Description" initial={item?.description} area />
      <div className={pair}>{milestoneField}{milestoneId && gateField}</div>
      <Check name="blocking" initial={item?.blocking} label="Block acceptance until this work is complete. Requires a milestone and committed work." />
      <div className={pair}>
        <Choice name="priority" label="Priority" options={["Low", "Normal", "High", "Critical"]} initial={item?.priority ?? "Normal"} required />
        <Field name="owner" label="Owner" initial={item?.owner} /><Field name="due" label="Due date" initial={item?.due} date />
        <Field name="source" label="Source or work item URL" initial={item?.source} />
      </div>
      <Field name="acceptance" label="Acceptance criteria" initial={item?.acceptance} area />
      <Field name="prerequisite" label="Prerequisite" initial={item?.prerequisite} />
      <Checks name="dependsOn" label="Depends on" options={plan.items.filter(i => i.id !== id)} initial={item?.dependsOn} />
      <Checks name="requirementIds" label="Requirements" options={requirements} initial={item?.requirementIds ?? (panel.requirementId ? [panel.requirementId] : [])} />
    </>
    case "milestone": return <>
      {header}<Field name="outcome" label="Expected outcome" initial={milestone?.outcome} area />
      <div className={pair}><Field name="owner" label="Owner" initial={milestone?.owner} /><Field name="due" label="Target date" initial={milestone?.due} date /></div>
      <Checks name="dependsOn" label="Depends on" options={plan.milestones.filter(m => m.id !== id)} initial={milestone?.dependsOn} />
    </>
    case "gate": return <>
      {header}{milestoneField}<Field name="criterion" label="Gate criterion" initial={gate?.criterion} required area />
      <Field name="owner" label="Owner" initial={gate?.owner} />
      <Check name="required" label="Required for milestone acceptance" initial={gate?.required ?? true} />
      <p className="text-sm text-muted-foreground">Open the saved gate to link requirements and schedule tests.</p>
    </>
    case "requirement": return <>
      <Field name="id" label="Requirement ID" initial={id} locked={!!id} required />
      <Field name="description" label="Requirement wording" initial={data.requirements.find(r => r.id === id)?.description} area required />
      <p className="text-sm text-muted-foreground">Designer and all backlogs in this workspace share this wording. Changes can invalidate evidence and decisions across plans.</p>
    </>
    case "mapping": return <>
      {gateField}
      <Choice name="requirementId" label="Requirement" options={requirements} required locked={!!panel.requirementId} initial={panel.requirementId} />
      <Choice name="basis" label="Mapping basis" options={basics} initial={basis} change={setBasis} required />
      <Field name="source" label="Source" initial={mapping?.source} required={basis === "Explicit"} />
      <Field name="rationale" label="Why this requirement applies" initial={mapping?.rationale} required={basis !== "Explicit"} area />
      <Check name="required" label="Require verification to accept the gate" initial={mapping?.required} />
      {mapping && <Check name="remove" label="Remove this mapping" />}
    </>
    case "scenario": return <>
      <Choice name="scenario" label="Designer business scenario" required options={scenarioOptions(data)} />
      <Choice name="action" label="Action" required options={["Link", "Unlink"]} initial="Link" />
    </>
    case "test": return <>
      {header}{gateField}<Field name="code" label="Reusable test code" initial={test?.code} />
      <Choice key={gateId} name="requirementId" label="Supporting requirement"
        options={requirements.filter(r => mappings(chosen).some(m => m.requirementId === r.id))} initial={test?.requirementId} />
      <Field name="criterion" label="Pass criteria" initial={test?.criterion} area required />
      <Check name="required" label="Required for gate acceptance" initial={test?.required ?? true} />
    </>
    case "baseline": return <Field name="name" label="Baseline name" required />
    case "decision": {
      const current = review(data, panel)
      return <>
        <p>Current assessment · {current.state}</p>
        <ul className="list-disc pl-5 text-sm">{current.blockers.map((reason, i) => <li key={i}>{reason}</li>)}</ul>
        <Choice name="outcome" label="Decision" required options={[...(!current.blockers.length ? ["Accepted"] : []),
          "Rejected", ...(panel.gateId ? ["Waived"] : []), "Reopened"]} />
        <Field name="reason" label="Decision reason" area required />
        <p className="text-sm text-muted-foreground">This decision will be retained with your account and the reviewed scope.</p>
      </>
    }
    case "evidence": {
      const options = obligations(data, gateId)
      const preselected = options.findIndex(p => p.target === panel.target?.target && p.targetId === panel.target.targetId)
      return <>
        {gateField}
        <Choice key={gateId} name="target" label="Applies to" required options={options.map((p, i) => ({ id: String(i + 1), title: p.target + " · " + p.targetId }))}
          initial={preselected < 0 ? "" : String(preselected + 1)} locked={!!panel.target} />
        <div className={pair}>
          <Choice name="stage" label="Stage" options={Object.keys(resultChoices)} required initial={stage} change={v => setStage(v === "Implementation" ? v : "Verification")} />
          <Choice key={stage} name="result" label="Result" required options={resultChoices[stage]} />
        </div>
        <Field name="summary" label="What was checked" area required /><Field name="source" label="Evidence source" required />
        <div className={pair}><Field name="environment" label="Environment" required /><Field name="revision" label="Build or revision" />
          <Field name="observedOn" label="Observed on (defaults to today)" date /><Field name="expires" label="Valid through" date /></div>
      </>
    }
  }
}

function review(data: View, panel: Panel) {
  const current = data.readiness.find(r => r.milestoneId === panel.milestoneId && r.gateId === (panel.gateId ?? null))
  if (!current) throw new Error("Refresh the milestone before deciding.")
  return current
}

export function prepare(form: FormData, panel: Panel, data: View): Mutation {
  const get = (name: string) => String(form.get(name) ?? "").trim()
  const optional = (name: string) => get(name) || null
  const many = (name: string) => form.getAll(name).map(String)
  const meta = { backlogId: data.backlogId, operationId: crypto.randomUUID(), expectedVersion: data.version }
  const id = get("id") || panel.kind.slice(0, 1).toUpperCase() + "-" + meta.operationId.slice(0, 8)
  const records = { milestone: data.plan.milestones, gate: data.plan.gates, test: data.plan.tests, item: data.plan.items }
  if (!panel.id && (panel.kind === "milestone" || panel.kind === "gate" || panel.kind === "test" || panel.kind === "item")
    && records[panel.kind].some(row => row.id === id)) {
    throw new Error("That ID is already in use. Open the existing record to edit it or choose a different ID.")
  }
  const title = get("title")
  const owner = optional("owner")
  const due = optional("due")
  const gateId = get("gateId")
  const milestoneId = get("milestoneId") || panel.milestoneId || ""
  const requirementId = get("requirementId")
  const required = form.has("required")
  const criterion = get("criterion")
  const source = optional("source")
  const dependsOn = many("dependsOn")
  switch (panel.kind) {
    case "item": return { ...meta, item: { id, title, owner, due, dependsOn, source, kind: get("kind"), state: get("state"), priority: get("priority"),
      milestoneId: optional("milestoneId"), gateId: gateId || null, description: optional("description"), blocking: form.has("blocking"),
      acceptance: optional("acceptance"), prerequisite: optional("prerequisite"), requirementIds: many("requirementIds"), supersededBy: optional("supersededBy") } }
    case "milestone": return { ...meta, milestone: { id, title, owner, due, dependsOn, outcome: optional("outcome") } }
    case "gate": return { ...meta, gate: { id, title, owner, required, criterion, milestoneId, requirements: mappings(byId(data.plan.gates, id)) } }
    case "test": return { ...meta, test: { id, title, gateId, criterion, required, code: optional("code"), requirementId: requirementId || null } }
    case "requirement": return { ...meta, requirement: { id, description: get("description"),
      expectedVersion: data.requirements.find(r => r.id === panel.id)?.descriptionVersion ?? null } }
    case "mapping": {
      const gate = byId(data.plan.gates, gateId)
      if (!gate) throw new Error("Select the gate to update.")
      if ((!panel.requirementId || !panel.gateId) && mappings(gate).some(m => m.requirementId === requirementId)) {
        throw new Error("This requirement is already linked. Open the gate and choose Edit mapping.")
      }
      const requirements = mappings(gate).filter(m => m.requirementId !== requirementId)
      if (!form.has("remove")) requirements.push({ requirementId, source, basis: get("basis"), rationale: optional("rationale"), required })
      return { ...meta, gate: { ...gate, requirements } }
    }
    case "scenario": {
      const { domainId, scenarioId } = data.scenarios[Number(get("scenario")) - 1]
      return { ...meta, scenario: { requirementId: panel.requirementId!, domainId, scenarioId, linked: get("action") === "Link" } }
    }
    case "baseline": return { ...meta, baseline: { milestoneId, name: get("name") } }
    case "decision": return { ...meta, decision: { milestoneId, gateId: panel.gateId ?? null, expectedScope: review(data, panel).scope,
      outcome: get("outcome"), reason: get("reason") } }
    case "evidence": {
      const target = obligations(data, gateId)[Number(get("target")) - 1]
      return { ...meta, evidence: { id, gateId, target: target.target, targetId: target.targetId, stage: get("stage"), result: get("result"),
        summary: get("summary"), source: get("source"), environment: get("environment"), revision: optional("revision"),
        observedOn: optional("observedOn"), expires: optional("expires") } }
    }
  }
}

export function afterSave(panel: Panel): Tab {
  switch (panel.kind) {
    case "mapping": return "gate"
    case "scenario": return "requirement"
    case "baseline": return "milestone"
    case "decision": return panel.gateId ? "gate" : "milestone"
    default: return panel.kind
  }
}
