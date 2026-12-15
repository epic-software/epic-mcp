import { flag, list, nullable, number, oneOf, PayloadMismatch, shape, text, type Parser } from "@epic/web-ui/payload"
import { createToolClient, ToolError, type ToolBridge } from "@epic/web-ui/tools"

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
const view = shape({ workspaceId: text, backlogId: text, backlogs: list(shape({ id: text, name: text })), version: text, plan: shape({
  revision: number, milestones: list(milestone), gates: list(gate), items: list(item), scenarios: list(link), tests: list(test),
  evidence: list(evidence), decisions: list(decision), baselines: list(baseline),
}), requirements: list(requirement), progress: list(progress), readiness: list(readiness), currentScope: list(baseline),
  scenarios: list(shape({ domainId: text, domainName: text, scenarioId: text, title: text })) })
const receipt = shape({ workspaceId: text, backlogId: text, operationId: text, revision: number })

function response<T>(data: Parser<T>) { return shape({ storage, host: note, data }) }

export const backlogParsers = {
  backlog_catalog: response(shape({ workspaces: list(workspace) })),
  backlog_read: response(view),
  backlog_requirement_save: response(shape({ workspaceId: text, operationId: text, submittedId: text, requirement })),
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
type Change = { createBacklog: string } | { renameBacklog: string } | { item: Work } | { milestone: Milestone } | { gate: Gate } | { test: Test }
  | { scenario: ReturnType<typeof link> } | { evidence: ReturnType<typeof observation> }
  | { baseline: { milestoneId: string; name: string } }
type RequirementEdit = { id: string; description: string; expectedVersion: string | null }
export type Mutation = { backlogId: string; operationId: string; expectedVersion: string } & (Change |
  { decision: Pick<ReturnType<typeof decision>, "milestoneId" | "gateId" | "outcome" | "reason"> & { expectedScope: string } }
  | { requirement: RequirementEdit })

export function refused(failure: unknown) {
  return failure instanceof ToolError && (failure.writeOutcome === "NotCommitted" || failure.writeOutcome === "Rejected")
}

export function backlogGateway(bridge: ToolBridge, selected: Storage) {
  const client = createToolClient(bridge)
  async function call<K extends keyof typeof backlogParsers>(name: K, args: Record<string, unknown>, signal?: AbortSignal) {
    type Result = ReturnType<typeof backlogParsers[K]>
    const result = await client.call(name, { ...args, storage: selected }, backlogParsers[name] as Parser<Result>, { signal })
    if (result.storage !== selected) throw new PayloadMismatch("Backlog returned a different storage.")
    return result
  }
  async function read(workspaceId: string, signal?: AbortSignal, backlogId = workspaceId) {
    const result = await call("backlog_read", { workspaceId, backlogId }, signal)
    if (result.data.workspaceId !== workspaceId || !result.data.version) throw new PayloadMismatch("Backlog returned a different workspace or no version.")
    const { backlogs } = result.data
    if (result.data.backlogId !== backlogId || !backlogs.some(b => b.id === backlogId) ||
      backlogs.some(b => !b.id || !b.name.trim()) || new Set(backlogs.map(b => b.id)).size !== backlogs.length) {
      throw new PayloadMismatch("Epic returned a different backlog or an invalid list of backlogs.")
    }
    return result.data
  }

  // Wording versions change on save. Replaying a committed edit with its old version would conflict.
  async function wordingSaved(workspaceId: string, backlogId: string, edit: RequirementEdit) {
    let current: View
    try {
      current = await read(workspaceId, undefined, backlogId)
    } catch {
      throw new PayloadMismatch("The saved wording could not be checked. Check it again before retrying.")
    }
    const row = current.requirements.find(r => r.id === edit.id)
    if (row?.description === edit.description && row.descriptionVersion) return true
    if (row?.descriptionVersion !== edit.expectedVersion) {
      throw new PayloadMismatch("The requirement changed. Close and refresh before editing it again.")
    }
    return false
  }

  return {
    catalog: (signal: AbortSignal) => call("backlog_catalog", {}, signal),
    read,
    async save(workspaceId: string, edit: Mutation, retry = false) {
      const { backlogId, operationId, expectedVersion } = edit
      if ("requirement" in edit) {
        const wording = edit.requirement
        if (retry && wording.expectedVersion && await wordingSaved(workspaceId, backlogId, wording)) return
        try {
          const { data } = await call("backlog_requirement_save", { workspaceId, requirement: { ...wording, operationId } })
          const saved = data.requirement
          if (data.workspaceId !== workspaceId || data.operationId !== operationId || data.submittedId !== wording.id ||
            !saved.id || saved.description !== wording.description || !saved.descriptionVersion) {
            throw new PayloadMismatch("The requirement save was not confirmed.")
          }
        } catch (failure) {
          if (refused(failure) || !wording.expectedVersion || !await wordingSaved(workspaceId, backlogId, wording)) throw failure
        }
        return
      }
      const result = "decision" in edit
        ? await call("backlog_decide", { workspaceId, decision: { ...edit.decision, backlogId, operationId, expectedVersion } })
        : await call("backlog_change", { workspaceId, change: edit })
      const destination = "createBacklog" in edit ? operationId : backlogId
      if (result.data.workspaceId !== workspaceId || result.data.backlogId !== destination ||
        result.data.operationId !== operationId || result.data.revision < 1) {
        throw new PayloadMismatch("The planning edit was not confirmed.")
      }
    },
  }
}
