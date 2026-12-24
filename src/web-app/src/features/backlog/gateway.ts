import { flag, list, nullable, number, oneOf, optional, PayloadMismatch, shape, text, type Parser } from "@epic/web-ui/payload"
import { createToolClient, ToolError, type ToolBridge } from "../../tools/tool-client.ts"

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
const fragment = shape({ section: oneOf("edit", "requirements", "baselines", "currentScope"), offset: number, length: number, base64: text })
const page = shape({ snapshot: text, offset: number, total: number, next: nullable(text), fragment: nullable(fragment) })
const view = shape({ page: optional(page), workspaceId: text, backlogId: text, backlogs: list(shape({ id: text, name: text })), version: text, plan: shape({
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

export const backlogStorage = "connected"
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

// The bridge returns the editing summary, catalogue rows, saved baselines and live comparisons in that order.
// A single obligation can include the wording of hundreds of requirements and need several messages.
async function completeReview(first: View, follow: (cursor: string) => Promise<View>): Promise<View> {
  if (!first.page) return first
  const { snapshot, total } = first.page
  function invalid(): never { throw new PayloadMismatch("Backlog returned inconsistent pages. Refresh the plan.") }
  if (!snapshot || !Number.isSafeInteger(total) || total < 1) invalid()
  let edit: View | undefined
  const requirements: View["requirements"] = []
  const baselines: View["plan"]["baselines"] = []
  const currentScope: View["currentScope"] = []
  let row = first
  let offset = 0
  let position = 0
  let piece: NonNullable<NonNullable<View["page"]>["fragment"]> | undefined
  const chunks: Uint8Array[] = []
  for (;;) {
    const page = row.page
    if (!page || page.snapshot !== snapshot || page.total !== total || page.offset !== offset ||
        row.plan.revision !== first.plan.revision || row.version !== first.version) invalid()
    const { fragment } = page
    if ((offset || fragment) && (row.backlogs.length || row.progress.length || row.readiness.length || row.scenarios.length ||
        row.plan.milestones.length || row.plan.items.length || row.plan.gates.length || row.plan.tests.length ||
        row.plan.scenarios.length || row.plan.evidence.length || row.plan.decisions.length)) invalid()
    const details = row.requirements.length + row.plan.baselines.length + row.currentScope.length
    if (fragment) {
      if (details || row.backlogs.length || fragment.offset !== position || !Number.isSafeInteger(fragment.length) ||
          (fragment.section === "edit") !== (offset === 0) ||
          (piece && (piece.section !== fragment.section || piece.length !== fragment.length))) invalid()
      piece = fragment
      try {
        const bytes = Uint8Array.from(atob(fragment.base64), c => c.charCodeAt(0))
        if (!bytes.length || position + bytes.length > fragment.length) invalid()
        chunks.push(bytes)
        position += bytes.length
        if (position === fragment.length) {
          const decoder = new TextDecoder("utf-8", { fatal: true })
          const json = chunks.map(chunk => decoder.decode(chunk, { stream: true })).join("") + decoder.decode()
          const value: unknown = JSON.parse(json)
          switch (fragment.section) {
            case "edit":
              edit = view(value, "edit")
              if (edit.page || edit.workspaceId !== first.workspaceId || edit.backlogId !== first.backlogId ||
                  edit.version !== first.version || edit.plan.revision !== first.plan.revision ||
                  edit.requirements.length || edit.plan.baselines.length || edit.currentScope.length) invalid()
              break
            case "requirements": requirements.push(requirement(value, "requirements")); break
            case "baselines": baselines.push(baseline(value, "baselines")); break
            case "currentScope": currentScope.push(baseline(value, "currentScope")); break
          }
          chunks.length = 0
          piece = undefined
          position = 0
          offset++
        }
      } catch {
        invalid()
      }
    } else {
      if (piece || (offset > 0 && (row.backlogs.length || !details))) invalid()
      if (offset === 0) {
        edit = row
        offset++
      }
      requirements.push(...row.requirements)
      baselines.push(...row.plan.baselines)
      currentScope.push(...row.currentScope)
      offset += details
    }
    if (offset > total || page.next !== (offset === total ? null : `${snapshot}.${offset}.${position}`)) invalid()
    if (page.next === null) break
    row = await follow(page.next)
  }
  if (!edit || position !== 0) invalid()
  return { ...edit, page: undefined, requirements, currentScope, plan: { ...edit.plan, baselines } }
}

export function backlogGateway(bridge: ToolBridge) {
  const client = createToolClient(bridge)
  async function call<K extends keyof typeof backlogParsers>(name: K, args: Record<string, unknown>, signal?: AbortSignal) {
    type Result = ReturnType<typeof backlogParsers[K]>
    const result = await client.call(name, { ...args, storage: backlogStorage }, backlogParsers[name] as Parser<Result>, { signal })
    if (result.storage !== backlogStorage) throw new PayloadMismatch("Backlog returned a different storage.")
    return result
  }
  async function read(workspaceId: string, caller?: AbortSignal, backlogId = workspaceId) {
    // All pages share one deadline, including an independent reread after an uncertain wording edit.
    const deadline = AbortSignal.timeout(100_000)
    const signal = caller ? AbortSignal.any([caller, deadline]) : deadline
    async function readPage(cursor?: string) {
      signal.throwIfAborted()
      const args = cursor ? { workspaceId, backlogId, cursor } : { workspaceId, backlogId }
      const { data } = await call("backlog_read", args, signal)
      if (data.workspaceId !== workspaceId || !data.version) throw new PayloadMismatch("Backlog returned a different workspace or no version.")
      if (data.backlogId !== backlogId) throw new PayloadMismatch("Epic returned a different backlog.")
      return data
    }
    const result = await completeReview(await readPage(), readPage)
    signal.throwIfAborted()
    const { backlogs } = result
    if (!backlogs.some(b => b.id === backlogId) ||
      backlogs.some(b => !b.id || !b.name.trim()) || new Set(backlogs.map(b => b.id)).size !== backlogs.length) {
      throw new PayloadMismatch("Epic returned a different backlog or an invalid list of backlogs.")
    }
    return result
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
