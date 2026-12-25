import type { CallOptions } from "../gateway.ts"
import { equal, operationCases, refusal, settle, stopped, type ConformanceAnswer, type ConformanceCase, type ConformanceOptions, type OperationCall, type OperationCheck } from "../conformance.ts"
import { backlogFixtures } from "./fixtures.ts"
import type { BacklogGateway } from "./gateway.ts"
import { backlogCatalog, backlogParsers, type BacklogOperation, type Mutation } from "./payloads.ts"
import { saveMutation } from "./save.ts"

export type { ConformanceAnswer, ConformanceCase, ConformanceFailure } from "../conformance.ts"

/** What the adapter sent, as far as every transport can tell. */
export interface ConformanceCall extends OperationCall<BacklogOperation> {
  /** The continuation of a review, when the adapter follows its pages. */
  cursor?: string
}

export type ConformanceServer = (call: ConformanceCall) => Promise<ConformanceAnswer>

export interface ConformanceTarget extends ConformanceOptions {
  /**
   * The adapter over a fake transport. The transport passes every request to the server, with the signal it was given,
   * turns an envelope into a successful answer and a failure into its own kind of failure, and passes a rejection on.
   */
  connect(server: ConformanceServer): BacklogGateway
  /** Whether the server sends a large review in pages for the adapter to join. A server can also join them itself. Yes by default. */
  paged?: boolean
}

const clone = structuredClone
const answers = {
  catalog: backlogCatalog(backlogParsers.catalog(clone(backlogFixtures.catalog), "")),
  read: backlogParsers.read(clone(backlogFixtures.read), "").data,
  change: backlogParsers.change(clone(backlogFixtures.change), "").data,
  decide: backlogParsers.decide(clone(backlogFixtures.decide), "").data,
  saveRequirement: backlogParsers.saveRequirement(clone(backlogFixtures.saveRequirement), "").data,
}
const { workspaceId, backlogId, version } = answers.read
const { milestones, decisions } = answers.read.plan
const wording = answers.saveRequirement.requirement

/** The edit that each fixture confirms. */
const plan = { backlogId, expectedVersion: version }
const { milestoneId, gateId, outcome, reason, scope } = decisions[0]
const edits: Record<"change" | "decide" | "saveRequirement", Mutation> = {
  change: { ...plan, operationId: answers.change.operationId, milestone: milestones[0] },
  decide: { ...plan, operationId: answers.decide.operationId, decision: { milestoneId, gateId, outcome, reason, expectedScope: scope } },
  saveRequirement: { ...plan, operationId: answers.saveRequirement.operationId,
    requirement: { id: answers.saveRequirement.submittedId, description: wording.description, expectedVersion: null } },
}

/** The request that each fixture answers. */
const requests: Record<BacklogOperation, (gateway: BacklogGateway, options?: CallOptions) => Promise<unknown>> = {
  catalog: (gateway, options) => gateway.catalog(options),
  read: (gateway, options) => gateway.read({ workspaceId, backlogId }, options),
  change: (gateway, options) => gateway.change({ workspaceId, change: { backlogId, operationId: answers.change.operationId,
    expectedVersion: version, milestone: milestones[0] } }, options),
  decide: (gateway, options) => gateway.decide({ workspaceId, decision: { backlogId, operationId: answers.decide.operationId,
    expectedVersion: version, milestoneId, gateId, outcome, reason, expectedScope: scope } }, options),
  saveRequirement: (gateway, options) => gateway.saveRequirement({ workspaceId, requirement: { id: answers.saveRequirement.submittedId,
    description: wording.description, expectedVersion: null, operationId: answers.saveRequirement.operationId } }, options),
}

/** What the shared cases need to know of one operation. An envelope of Backlog has its value in `data`. */
function checkOf(operation: BacklogOperation): OperationCheck<BacklogGateway> {
  const envelope = backlogFixtures[operation]
  return {
    envelope, answer: answers[operation], request: requests[operation],
    unusable: [{ ...envelope as object, data: undefined }, null, "<!doctype html>"],
    edit: operation === "catalog" || operation === "read" ? undefined
      : gateway => repeat => saveMutation(gateway, workspaceId, clone(edits[operation]), repeat),
  }
}
const checks: Record<BacklogOperation, OperationCheck<BacklogGateway>> = { catalog: checkOf("catalog"), read: checkOf("read"),
  change: checkOf("change"), decide: checkOf("decide"), saveRequirement: checkOf("saveRequirement") }

/**
 * What every adapter of `BacklogGateway` has to do, whatever its transport is. The cases belong to no test runner:
 * register each one under its name and await `run`, which rejects with the first difference.
 */
export function backlogConformance({ connect, paged: joinsPages = true, ...options }: ConformanceTarget): ConformanceCase[] {
  const cases = operationCases(connect, checks, options)
  function check(name: string, run: () => Promise<void>) { cases.push({ name, run }) }

  if (joinsPages) check("read joins the pages of a large review", async () => {
    const { gateway, cursors } = paged()
    equal(await requests.read(gateway), { ...answers.read, page: undefined }, "the joined review")
    equal(cursors, [undefined, "review.1.0"], "the cursors that were sent")
  })

  check("read asks for no further page once its caller left", async () => {
    const caller = new AbortController()
    const { gateway, cursors } = paged(() => caller.abort())
    stopped(await settle(requests.read(gateway, { signal: caller.signal })), caller.signal)
    equal(cursors, [undefined], "the cursors that were sent")
  })

  if (options.writes !== false) {
    const other = "10000000-0000-0000-0000-0000000000ff"
    /** One write against a receipt that has the agreed shape and confirms another edit. */
    const mistaken = (operation: "change" | "decide" | "saveRequirement", name: string, difference: object) => check(operation + " refuses the receipt of " + name, async () => {
      const envelope = clone(backlogFixtures[operation]) as { data: object }
      const gateway = connect(async () => ({ envelope: { ...envelope, data: { ...envelope.data, ...difference } } }))
      refusal(await settle(requests[operation](gateway)), { kind: "invalid-response" })
    })
    for (const operation of ["change", "decide", "saveRequirement"] as const) mistaken(operation, "another operation", { operationId: other })
    mistaken("saveRequirement", "another submitted requirement", { submittedId: answers.saveRequirement.submittedId + "-other" })
  }

  /** A server that sends the review of the fixture in two pages: the plan, and then its details. */
  function paged(sentPage?: () => void) {
    const cursors: (string | undefined)[] = []
    const { data } = backlogParsers.read(clone(backlogFixtures.read), "")
    const { plan, requirements, currentScope } = data
    const page = { snapshot: "review", offset: 0, total: 1 + requirements.length + plan.baselines.length + currentScope.length, fragment: null, next: "review.1.0" }
    const first = { ...data, requirements: [], currentScope: [], plan: { ...plan, baselines: [] }, page }
    const second = { ...data, backlogs: [], progress: [], readiness: [], scenarios: [], page: { ...page, offset: 1, next: null },
      plan: { ...plan, milestones: [], gates: [], items: [], scenarios: [], tests: [], evidence: [], decisions: [] } }
    const gateway = connect(async ({ cursor }) => {
      cursors.push(cursor)
      sentPage?.()
      return { envelope: { ...backlogFixtures.read as object, data: cursor === undefined ? first : second } }
    })
    return { gateway, cursors }
  }

  return cases
}
