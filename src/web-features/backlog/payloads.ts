import { flag, list, nullable, number, oneOf, optional, shape, text, type Parser } from "@epic/web-ui/payload"
import { GatewayError } from "../errors.ts"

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

/**
 * The parser of the answer envelope of each operation. Every adapter reads its answers with these, so a payload
 * becomes a domain value in one place. The caller of a parser decides whether the storage and the IDs are the ones it asked for.
 */
export const backlogParsers = {
  catalog: response(shape({ workspaces: list(workspace) })),
  read: response(view),
  saveRequirement: response(shape({ workspaceId: text, operationId: text, submittedId: text, requirement })),
  change: response(receipt),
  decide: response(receipt),
}
export type BacklogOperation = keyof typeof backlogParsers

/** The storage of every shared Backlog. A view never shows the plans of one installation. */
export const backlogStorage = "connected"

/** The workspaces with the name of the host that lists them, from the catalog envelope. */
export function backlogCatalog({ host, data }: ReturnType<typeof backlogParsers.catalog>) {
  return { host, workspaces: data.workspaces }
}

export type BacklogCatalog = ReturnType<typeof backlogCatalog>
export type PlanReceipt = ReturnType<typeof receipt>
export type RequirementReceipt = ReturnType<typeof backlogParsers.saveRequirement>["data"]
export type View = ReturnType<typeof view>
export type Gate = ReturnType<typeof gate>
type Work = ReturnType<typeof item>
type Test = ReturnType<typeof test>
type Milestone = ReturnType<typeof milestone>
export type Progress = ReturnType<typeof progress>
export type Change = { createBacklog: string } | { renameBacklog: string } | { item: Work } | { milestone: Milestone } | { gate: Gate } | { test: Test }
  | { scenario: ReturnType<typeof link> } | { evidence: ReturnType<typeof observation> }
  | { baseline: { milestoneId: string; name: string } }
export type RequirementEdit = { id: string; description: string; expectedVersion: string | null }
export type Decision = Pick<ReturnType<typeof decision>, "milestoneId" | "gateId" | "outcome" | "reason"> & { expectedScope: string }
/** What ties an edit to the plan it was made on, and an exact retry to the first attempt. */
export type EditIdentity = { backlogId: string; operationId: string; expectedVersion: string }
export type Mutation = EditIdentity & (Change | { decision: Decision } | { requirement: RequirementEdit })

export function refused(failure: unknown) {
  return failure instanceof GatewayError && (failure.writeOutcome === "NotCommitted" || failure.writeOutcome === "Rejected")
}

// The server returns the editing summary, catalogue rows, saved baselines and live comparisons in that order.
// A single obligation can include the wording of hundreds of requirements and need several messages.
async function completeReview(first: View, follow: (cursor: string) => Promise<View>): Promise<View> {
  if (!first.page) return first
  const { snapshot, total } = first.page
  function invalid(): never { throw new GatewayError("invalid-response", "Backlog returned inconsistent pages. Refresh the plan.") }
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

/** Reads every page of one review and joins them. The plan it returns lists itself among distinct, named backlogs. */
export async function readReview(readPage: (cursor?: string) => Promise<View>): Promise<View> {
  const result = await completeReview(await readPage(), readPage)
  const { backlogId, backlogs } = result
  if (!backlogs.some(b => b.id === backlogId) ||
    backlogs.some(b => !b.id || !b.name.trim()) || new Set(backlogs.map(b => b.id)).size !== backlogs.length) {
    throw new GatewayError("invalid-response", "Epic returned a different backlog or an invalid list of backlogs.")
  }
  return result
}
