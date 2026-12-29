import { GatewayError } from "./errors.ts"

/** What a component test can see and steer of a gateway that lives in memory. */
export interface GatewayMemory<Operation extends string> {
  /** Every call that reached the gateway, in order. */
  readonly calls: readonly { operation: Operation; request?: unknown }[]
  /** Lets the next call of this operation fail. With `applied` the write takes effect first, as when only its reply was lost. */
  failNext(operation: Operation, failure: GatewayError, options?: { applied?: boolean }): void
}

/** The parts of every in-memory gateway: its record of the calls, the failures that a test planned and the receipts it keeps. */
export function createMemory<Operation extends string>() {
  const calls: { operation: Operation; request?: unknown }[] = []
  const failures = new Map<Operation, { failure: GatewayError; applied: boolean }>()
  const receipts = new Map<string, { request: string; receipt: unknown }>()

  async function run<T>(operation: Operation, request: unknown, signal: AbortSignal | undefined, answer: () => T): Promise<T> {
    signal?.throwIfAborted()
    calls.push({ operation, request: structuredClone(request) })
    // An answer always arrives later than the call, as over any transport.
    await Promise.resolve()
    signal?.throwIfAborted()
    const planned = failures.get(operation)
    failures.delete(operation)
    if (planned && !planned.applied) throw planned.failure
    const result = structuredClone(answer())
    if (planned) throw planned.failure
    return result
  }

  /** Answers an identical repeat with the first receipt, as the server does. Another edit under the same operation ID conflicts. */
  function once<T>(operationId: string, request: unknown, save: () => T): T {
    const body = JSON.stringify(request)
    const known = receipts.get(operationId)
    if (known && known.request !== body)
      throw new GatewayError("write-rejected", "This operation ID belongs to another edit.", { writeOutcome: "Rejected" })
    if (known) return known.receipt as T
    const receipt = save()
    receipts.set(operationId, { request: body, receipt })
    return receipt
  }

  const memory: GatewayMemory<Operation> = {
    calls,
    failNext(operation, failure, { applied = false } = {}) { failures.set(operation, { failure, applied }) },
  }
  return { memory, run, once }
}
