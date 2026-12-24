import type { CallOptions } from "../gateway.ts"
import { GatewayError, type FailureKind, type WriteOutcome } from "../errors.ts"
import { backlogFixtures } from "./fixtures.ts"
import type { BacklogGateway } from "./gateway.ts"
import { backlogCatalog, backlogParsers, refused, type BacklogOperation, type Mutation } from "./payloads.ts"
import { saveMutation } from "./save.ts"

/** A failure that the fake transport has to produce, in the way its server, its host or its network would. */
export interface ConformanceFailure {
  kind: Exclude<FailureKind, "invalid-response">
  message: string
  code?: string
  writeOutcome?: WriteOutcome
}

/** What the adapter sent, as far as every transport can tell. */
export interface ConformanceCall {
  operation: BacklogOperation
  /** The continuation of a review, when the adapter follows its pages. */
  cursor?: string
  signal?: AbortSignal
}

export type ConformanceAnswer = { envelope: unknown } | { failure: ConformanceFailure }
export type ConformanceServer = (call: ConformanceCall) => Promise<ConformanceAnswer>

export interface ConformanceTarget {
  /**
   * The adapter over a fake transport. The transport passes every request to the server, with the signal it was given,
   * turns an envelope into a successful answer and a failure into its own kind of failure, and passes a rejection on.
   */
  connect(server: ConformanceServer): BacklogGateway
  /** Whether an application stands between the view and the server. Without one, nothing can refuse a call on the way. */
  hosted: boolean
  /** Whether the adapter sends writes. One that does not refuses each of them itself, as not committed. Yes by default. */
  writes?: boolean
  /** Whether a failure carries the words of its source. Without them the kind, the code and the outcome still have to arrive. Yes by default. */
  wording?: boolean
  /**
   * The code with which the transport reports each outcome of a failed write, when it has codes of its own. The suite then hands
   * out that code and expects it back. An outcome that is not named keeps `MOD409`, the conflict of the Epic server.
   */
  codes?: { readonly [Outcome in WriteOutcome]?: string }
  /** Whether the server sends a large review in pages for the adapter to join. A server can also join them itself. Yes by default. */
  paged?: boolean
}

export interface ConformanceCase {
  name: string
  run(): Promise<void>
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
const operations = Object.keys(requests) as BacklogOperation[]
const writes = ["change", "decide", "saveRequirement"] as const satisfies readonly BacklogOperation[]
const isWrite = (operation: BacklogOperation) => writes.some(write => write === operation)

/**
 * What every adapter of `BacklogGateway` has to do, whatever its transport is. The cases belong to no test runner:
 * register each one under its name and await `run`, which rejects with the first difference.
 */
export function backlogConformance({ connect, hosted, writes: sendsWrites = true, wording: carriesWording = true, paged: joinsPages = true, codes = {} }: ConformanceTarget): ConformanceCase[] {
  const cases: ConformanceCase[] = []
  function check(name: string, run: () => Promise<void>) { cases.push({ name, run }) }

  /** Compares a failure of the source. Its words count only for a transport that passes them on. */
  function reported(outcome: PromiseSettledResult<unknown>, failure: ConformanceFailure) {
    refusal(outcome, carriesWording ? failure : { ...failure, message: undefined })
  }

  /** Runs one request against one answer, and tells how often the adapter sent it. */
  async function attempt(operation: BacklogOperation, answer: ConformanceAnswer) {
    const sent: BacklogOperation[] = []
    const gateway = connect(async call => {
      sent.push(call.operation)
      return clone(answer)
    })
    const [outcome] = await Promise.allSettled([requests[operation](gateway)])
    equal(sent, [operation], "the requests that were sent")
    return outcome
  }

  for (const operation of operations.filter(name => sendsWrites || !isWrite(name))) {
    check(operation + " returns the value of its envelope", async () => {
      const outcome = await attempt(operation, { envelope: backlogFixtures[operation] })
      if (outcome.status === "rejected") throw outcome.reason
      equal(outcome.value, answers[operation], "the answer")
    })

    check(operation + " refuses an answer without the agreed shape", async () => {
      for (const envelope of [{ ...backlogFixtures[operation] as object, data: undefined }, null, "<!doctype html>"]) {
        refusal(await attempt(operation, { envelope }), { kind: "invalid-response" })
      }
    })

    const failures: ConformanceFailure[] = [
      { kind: "rejected", message: "The workspace is unavailable.", code: "MOD404" },
      { kind: "transport", message: "The connection was lost." },
      ...(hosted ? [{ kind: "host-refused", message: "The application refused the call." } as const] : []),
    ]
    for (const failure of failures) {
      check(operation + " reports a failure of the kind " + failure.kind, async () => {
        reported(await attempt(operation, { failure }), failure)
      })
    }

    check(operation + " sends nothing for a caller that already left", async () => {
      let sent = 0
      const gateway = connect(async () => {
        sent++
        return { envelope: clone(backlogFixtures[operation]) }
      })
      const signal = AbortSignal.abort()
      stopped(await settle(requests[operation](gateway, { signal })), signal)
      equal(sent, 0, "the number of requests")
    })

    check(operation + " stops when its caller leaves", async () => {
      const caller = new AbortController()
      const interrupted: boolean[] = []
      const gateway = connect(async ({ signal }) => {
        caller.abort()
        interrupted.push(signal?.aborted === true)
        // A transport that knows the signal gives up. One that does not know it answers.
        signal?.throwIfAborted()
        return { envelope: clone(backlogFixtures[operation]) }
      })
      stopped(await settle(requests[operation](gateway, { signal: caller.signal })), caller.signal)
      equal(interrupted, [true], "whether the one request carried the signal of its caller")
    })
  }

  if (!sendsWrites) for (const operation of writes) {
    check(operation + " is refused without a request", async () => {
      let sent = 0
      const gateway = connect(async () => {
        sent++
        return { envelope: clone(backlogFixtures[operation]) }
      })
      refusal(await settle(requests[operation](gateway)), { writeOutcome: "NotCommitted" })
      equal(sent, 0, "the number of requests")
    })
  }

  if (sendsWrites) for (const operation of writes) {
    for (const writeOutcome of ["Rejected", "NotCommitted", "Unknown"] as const) {
      check(operation + " reports the write outcome " + writeOutcome + " and does not send again", async () => {
        // Only a server that is sure about it says that the write did not happen.
        const kind = writeOutcome === "Unknown" ? "rejected" : "write-rejected"
        const failure: ConformanceFailure = { kind, message: "The edit was not saved.", code: codes[writeOutcome] ?? "MOD409", writeOutcome }
        reported(await attempt(operation, { failure }), failure)
      })
    }

    check(operation + " stays unknown when a repeat of an unknown attempt is refused", async () => {
      const refusals = (["Rejected", "NotCommitted"] as const).map(writeOutcome =>
        ({ failure: { kind: "write-rejected", message: "The edit was not saved.", code: codes[writeOutcome] ?? "MOD409", writeOutcome } }) as const)
      const lost = { failure: { kind: "transport", message: "The connection was lost." } } as const
      const attempts: ConformanceAnswer[] = [lost, ...refusals, { envelope: backlogFixtures[operation] }]
      const sent: BacklogOperation[] = []
      const gateway = connect(async call => {
        sent.push(call.operation)
        return clone(attempts[sent.length - 1])
      })
      for (const index of attempts.keys()) {
        const outcome = await settle(saveMutation(gateway, workspaceId, clone(edits[operation]), index > 0))
        if (index === attempts.length - 1) {
          if (outcome.status === "rejected") throw new Error("The receipt of a repeat did not confirm the edit.", { cause: outcome.reason })
        } else if (outcome.status === "fulfilled" || refused(outcome.reason)) {
          throw new Error("Attempt " + (index + 1) + " settled an edit whose first attempt may have been saved.")
        }
      }
      equal(sent, attempts.map(() => operation), "the requests that were sent")
    })
  }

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

async function settle(pending: Promise<unknown>) {
  const [outcome] = await Promise.allSettled([pending])
  return outcome
}

function refusal(outcome: PromiseSettledResult<unknown>, expected: { kind?: FailureKind; message?: string; code?: string; writeOutcome?: WriteOutcome }) {
  if (outcome.status === "fulfilled") throw new Error("The call succeeded instead of failing as " + (expected.kind ?? expected.writeOutcome) + ".")
  const failure: unknown = outcome.reason
  if (!(failure instanceof GatewayError)) throw new Error("The call did not reject with a GatewayError.", { cause: failure })
  // An adapter that refuses by itself may choose the kind and the code. The outcome tells its caller that nothing was saved.
  const { kind = failure.kind, code = expected.kind ? undefined : failure.code, writeOutcome } = expected
  equal({ kind: failure.kind, code: failure.code, writeOutcome: failure.writeOutcome }, { kind, code, writeOutcome }, "the failure")
  if (!failure.message.includes(expected.message ?? "")) throw new Error("The failure lost the words of its source: " + failure.message)
}

function stopped(outcome: PromiseSettledResult<unknown>, signal: AbortSignal) {
  if (outcome.status === "fulfilled") throw new Error("The call answered a caller that had left.")
  if (outcome.reason !== signal.reason) throw new Error("The call did not reject with the reason of its signal.", { cause: outcome.reason })
}

/** Members in any order, and a member without a value like a missing one. */
function canonical(value: unknown): unknown {
  if (Array.isArray(value)) return value.map(canonical)
  if (typeof value !== "object" || value === null) return value
  return Object.fromEntries(Object.entries(value).filter(([, item]) => item !== undefined)
    .sort(([a], [b]) => a < b ? -1 : 1).map(([key, item]) => [key, canonical(item)]))
}

function equal(actual: unknown, expected: unknown, subject: string) {
  const [found, wanted] = [actual, expected].map(value => JSON.stringify(canonical(value)))
  if (found !== wanted) throw new Error("Expected " + subject + " to be " + wanted + ", but found " + found + ".")
}
