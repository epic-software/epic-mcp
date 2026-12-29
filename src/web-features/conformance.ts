import { GatewayError, type FailureKind, type WriteOutcome } from "./errors.ts"
import type { CallOptions } from "./gateway.ts"
import { refused } from "./write.ts"

/** A failure that the fake transport has to produce, in the way its server, its host or its network would. */
export interface ConformanceFailure {
  kind: Exclude<FailureKind, "invalid-response">
  message: string
  code?: string
  writeOutcome?: WriteOutcome
}

/** What the adapter sent, as far as every transport can tell. */
export interface OperationCall<Operation extends string> {
  operation: Operation
  signal?: AbortSignal
}

export type ConformanceAnswer = { envelope: unknown } | { failure: ConformanceFailure }

/** What a transport or its server does not do, whatever the feature is. */
export interface ConformanceOptions {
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
}

export interface ConformanceCase {
  name: string
  run(): Promise<void>
}

/** One operation of a gateway, with the answer that its fixture has to give. */
export interface OperationCheck<Gateway> {
  envelope: unknown
  answer: unknown
  /** Envelopes without the agreed shape. */
  unusable: readonly unknown[]
  request(gateway: Gateway, options?: CallOptions): Promise<unknown>
  /** Present for a write: one edit that is sent again until it is confirmed, by the rule of the feature. */
  edit?(gateway: Gateway): (repeat: boolean) => Promise<unknown>
}

/** The cases that every operation of every feature shares. A feature adds the ones that only it has. */
export function operationCases<Gateway, Operation extends string>(
  connect: (server: (call: OperationCall<Operation>) => Promise<ConformanceAnswer>) => Gateway,
  checks: Readonly<Partial<Record<Operation, OperationCheck<Gateway>>>>,
  { hosted, writes: sendsWrites = true, wording: carriesWording = true, codes = {} }: ConformanceOptions,
): ConformanceCase[] {
  const cases: ConformanceCase[] = []
  const operations = Object.entries(checks) as [Operation, OperationCheck<Gateway>][]
  const writes = operations.filter(([, { edit }]) => edit)
  function check(name: string, run: () => Promise<void>) { cases.push({ name, run }) }

  /** Compares a failure of the source. Its words count only for a transport that passes them on. */
  function reported(outcome: PromiseSettledResult<unknown>, failure: ConformanceFailure) {
    refusal(outcome, carriesWording ? failure : { ...failure, message: undefined })
  }

  /** Runs one request against one answer, and tells how often the adapter sent it. */
  async function attempt(operation: Operation, request: OperationCheck<Gateway>["request"], answer: ConformanceAnswer) {
    const sent: Operation[] = []
    const gateway = connect(async call => {
      sent.push(call.operation)
      return structuredClone(answer)
    })
    const outcome = await settle(request(gateway))
    equal(sent, [operation], "the requests that were sent")
    return outcome
  }

  for (const [operation, { envelope, answer, unusable, request, edit }] of operations) {
    if (edit && !sendsWrites) continue
    check(operation + " returns the value of its envelope", async () => {
      const outcome = await attempt(operation, request, { envelope })
      if (outcome.status === "rejected") throw outcome.reason
      equal(outcome.value, answer, "the answer")
    })

    check(operation + " refuses an answer without the agreed shape", async () => {
      for (const envelope of unusable) refusal(await attempt(operation, request, { envelope }), { kind: "invalid-response" })
    })

    const failures: ConformanceFailure[] = [
      { kind: "rejected", message: "The workspace is unavailable.", code: "MOD404" },
      { kind: "transport", message: "The connection was lost." },
      ...(hosted ? [{ kind: "host-refused", message: "The application refused the call." } as const] : []),
    ]
    for (const failure of failures) {
      check(operation + " reports a failure of the kind " + failure.kind, async () => {
        reported(await attempt(operation, request, { failure }), failure)
      })
    }

    check(operation + " sends nothing for a caller that already left", async () => {
      let sent = 0
      const gateway = connect(async () => {
        sent++
        return { envelope: structuredClone(envelope) }
      })
      const signal = AbortSignal.abort()
      stopped(await settle(request(gateway, { signal })), signal)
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
        return { envelope: structuredClone(envelope) }
      })
      stopped(await settle(request(gateway, { signal: caller.signal })), caller.signal)
      equal(interrupted, [true], "whether the one request carried the signal of its caller")
    })
  }

  if (!sendsWrites) for (const [operation, { envelope, request }] of writes) {
    check(operation + " is refused without a request", async () => {
      let sent = 0
      const gateway = connect(async () => {
        sent++
        return { envelope: structuredClone(envelope) }
      })
      refusal(await settle(request(gateway)), { writeOutcome: "NotCommitted" })
      equal(sent, 0, "the number of requests")
    })
  }

  if (sendsWrites) for (const [operation, { envelope, request, edit }] of writes) {
    for (const writeOutcome of ["Rejected", "NotCommitted", "Unknown"] as const) {
      check(operation + " reports the write outcome " + writeOutcome + " and does not send again", async () => {
        // Only a server that is sure about it says that the write did not happen.
        const kind = writeOutcome === "Unknown" ? "rejected" : "write-rejected"
        const failure: ConformanceFailure = { kind, message: "The edit was not saved.", code: codes[writeOutcome] ?? "MOD409", writeOutcome }
        reported(await attempt(operation, request, { failure }), failure)
      })
    }

    check(operation + " stays unknown when a repeat of an unknown attempt is refused", async () => {
      const refusals = (["Rejected", "NotCommitted"] as const).map(writeOutcome =>
        ({ failure: { kind: "write-rejected", message: "The edit was not saved.", code: codes[writeOutcome] ?? "MOD409", writeOutcome } }) as const)
      const lost = { failure: { kind: "transport", message: "The connection was lost." } } as const
      const attempts: ConformanceAnswer[] = [lost, ...refusals, { envelope }]
      const sent: Operation[] = []
      const save = edit!(connect(async call => {
        sent.push(call.operation)
        return structuredClone(attempts[sent.length - 1])
      }))
      for (const index of attempts.keys()) {
        const outcome = await settle(save(index > 0))
        if (index === attempts.length - 1) {
          if (outcome.status === "rejected") throw new Error("The receipt of a repeat did not confirm the edit.", { cause: outcome.reason })
        } else if (outcome.status === "fulfilled" || refused(outcome.reason)) {
          throw new Error("Attempt " + (index + 1) + " settled an edit whose first attempt may have been saved.")
        }
      }
      equal(sent, attempts.map(() => operation), "the requests that were sent")
    })
  }

  return cases
}

export async function settle(pending: Promise<unknown>) {
  const [outcome] = await Promise.allSettled([pending])
  return outcome
}

export function refusal(outcome: PromiseSettledResult<unknown>, expected: { kind?: FailureKind; message?: string; code?: string; writeOutcome?: WriteOutcome }) {
  if (outcome.status === "fulfilled") throw new Error("The call succeeded instead of failing as " + (expected.kind ?? expected.writeOutcome) + ".")
  const failure: unknown = outcome.reason
  if (!(failure instanceof GatewayError)) throw new Error("The call did not reject with a GatewayError.", { cause: failure })
  // An adapter that refuses by itself may choose the kind and the code. The outcome tells its caller that nothing was saved.
  const { kind = failure.kind, code = expected.kind ? undefined : failure.code, writeOutcome } = expected
  equal({ kind: failure.kind, code: failure.code, writeOutcome: failure.writeOutcome }, { kind, code, writeOutcome }, "the failure")
  if (!failure.message.includes(expected.message ?? "")) throw new Error("The failure lost the words of its source: " + failure.message)
}

export function stopped(outcome: PromiseSettledResult<unknown>, signal: AbortSignal) {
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

export function equal(actual: unknown, expected: unknown, subject: string) {
  const [found, wanted] = [actual, expected].map(value => JSON.stringify(canonical(value)))
  if (found !== wanted) throw new Error("Expected " + subject + " to be " + wanted + ", but found " + found + ".")
}
