import { flag, list, nullable, number, oneOf, PayloadMismatch, shape, text, type Parser } from "@epic/web-ui/payload"
import { createToolClient, type ToolBridge } from "@epic/web-ui/tools"

const note = nullable(text)
const ids = nullable(list(text))
const storage = oneOf("local", "connected")
const workspace = shape({ id: text, name: text, code: text })
const requirement = shape({ id: text, description: text, descriptionVersion: text })
const milestone = shape({ id: text, title: text, due: note, owner: note, outcome: note, dependsOn: ids })
const mapping = shape({ requirementId: text, basis: text, required: flag, source: note, rationale: note })
const gate = shape({ id: text, milestoneId: text, title: text, criterion: text, owner: note, required: flag, requirements: nullable(list(mapping)) })
const test = shape({ id: text, gateId: text, title: text, criterion: text, code: note, requirementId: note, required: flag })
const item = shape({ id: text, title: text, kind: text, state: text, description: note, milestoneId: note, gateId: note, owner: note,
  due: note, priority: text, blocking: flag, requirementIds: ids, dependsOn: ids, prerequisite: note, acceptance: note, source: note, supersededBy: note })
const link = shape({ requirementId: text, domainId: text, scenarioId: text, linked: flag })
const target = { gateId: text, target: text, targetId: text }
const observation = shape({ ...target, id: text, stage: text, result: text, summary: text, source: text, environment: text,
  revision: note, expires: note, observedOn: note })
const recorded = { actor: text, recordedAt: text }
const evidence = shape({ ...recorded, observation, scope: text })
const decision = shape({ ...recorded, milestoneId: text, gateId: note, outcome: text, reason: text, scope: text })
const baseline = shape({ ...recorded, milestoneId: text, name: text, scope: list(shape({ key: text, text })) })
const progress = shape({ ...target, implementation: text, verification: text })
const readiness = shape({ milestoneId: text, gateId: note, state: text, blockers: list(text), scope: text })
const view = shape({ workspaceId: text, version: text, plan: shape({
  revision: number, milestones: list(milestone), gates: list(gate), items: list(item), scenarios: list(link), tests: list(test),
  evidence: list(evidence), decisions: list(decision), baselines: list(baseline),
}), requirements: list(requirement), progress: list(progress), readiness: list(readiness), currentScope: list(baseline),
  scenarios: list(shape({ domainId: text, domainName: text, scenarioId: text, title: text })) })
const receipt = shape({ workspaceId: text, operationId: text, revision: number })

function response<T>(data: Parser<T>) { return shape({ storage, host: note, data }) }

export const backlogParsers = {
  backlog_catalog: response(shape({ workspaces: list(workspace) })),
  backlog_read: response(view),
  backlog_requirement_save: response(requirement),
  backlog_change: response(receipt),
  backlog_decide: response(receipt),
}

export type Storage = ReturnType<typeof storage>
export type View = ReturnType<typeof view>
export type Gate = ReturnType<typeof gate>
type Work = ReturnType<typeof item>
type Test = ReturnType<typeof test>
type Milestone = ReturnType<typeof milestone>
export type Progress = ReturnType<typeof progress>
type Change = { item: Work } | { milestone: Milestone } | { gate: Gate } | { test: Test }
  | { scenario: ReturnType<typeof link> } | { evidence: ReturnType<typeof observation> }
  | { baseline: { milestoneId: string; name: string } }
export type Mutation = { operationId: string; expectedVersion: string } & (Change |
  { decision: Pick<ReturnType<typeof decision>, "milestoneId" | "gateId" | "outcome" | "reason"> & { expectedScope: string } }
  | { requirement: { id: string; description: string; expectedVersion: string | null } })

export function backlogGateway(bridge: ToolBridge, selected: Storage) {
  const client = createToolClient(bridge)
  async function call<K extends keyof typeof backlogParsers>(name: K, args: Record<string, unknown>, signal?: AbortSignal) {
    type Result = ReturnType<typeof backlogParsers[K]>
    const result = await client.call(name, { ...args, storage: selected }, backlogParsers[name] as Parser<Result>, { signal })
    if (result.storage !== selected) throw new PayloadMismatch("Backlog returned a different storage.")
    return result
  }
  return {
    catalog: (signal: AbortSignal) => call("backlog_catalog", {}, signal),
    async read(workspaceId: string, signal: AbortSignal) {
      const result = await call("backlog_read", { workspaceId }, signal)
      if (result.data.workspaceId !== workspaceId || !result.data.version) throw new PayloadMismatch("Backlog returned a different workspace or no version.")
      return result.data
    },
    async save(workspaceId: string, edit: Mutation) {
      if ("requirement" in edit) {
        const { data } = await call("backlog_requirement_save", { workspaceId, requirement: edit.requirement })
        if (data.id !== edit.requirement.id.toUpperCase() || data.description !== edit.requirement.description || !data.descriptionVersion) {
          throw new PayloadMismatch("The requirement save was not confirmed.")
        }
        return
      }
      const { operationId, expectedVersion } = edit
      const result = "decision" in edit
        ? await call("backlog_decide", { workspaceId, decision: { ...edit.decision, operationId, expectedVersion } })
        : await call("backlog_change", { workspaceId, change: edit })
      if (result.data.workspaceId !== workspaceId || result.data.operationId !== operationId || result.data.revision < 1) {
        throw new PayloadMismatch("The planning edit was not confirmed.")
      }
    },
  }
}
