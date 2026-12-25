import { GatewayError } from "./errors.ts"

/** Whether a failed write certainly saved nothing. Any other failure leaves open whether it did. */
export function refused(failure: unknown) {
  return failure instanceof GatewayError && (failure.writeOutcome === "NotCommitted" || failure.writeOutcome === "Rejected")
}

/**
 * Sends one write. A `repeat` sends an edit again whose earlier attempt ended unknown. The refusal of a repeat is true of that
 * request only, because the earlier attempt may have been saved. It therefore rejects with the outcome `Unknown`, so an outcome
 * that `refused` accepts always means that nothing of this edit was saved.
 */
export async function sendWrite<T>(send: () => Promise<T>, repeat: boolean): Promise<T> {
  try {
    return await send()
  } catch (failure) {
    if (!repeat || !(failure instanceof GatewayError) || !refused(failure)) throw failure
    throw new GatewayError("rejected", "This attempt was not accepted, but an earlier one may have been saved. " + failure.message,
      { cause: failure, code: failure.code, writeOutcome: "Unknown", member: failure.member })
  }
}

/** One edit from its first request until a confirmation, over any number of attempts. */
export interface WriteAttempt {
  /** Whether an earlier request of this edit may have been saved. */
  readonly uncertain: boolean
  /**
   * Sends the edit with its operation ID. An identical body after an unknown outcome is a repeat and keeps the ID. Another body, or
   * an edit after a refusal, gets a new one. Once a request ended unknown, only a confirmation settles the edit: see `sendWrite`.
   */
  send<Body extends object, Result>(body: Body, send: (request: Body & { operationId: string }) => Promise<Result>): Promise<Result>
  /** Forgets the earlier requests, for a caller that read back what the server holds. */
  settle(): void
}

export function createWriteAttempt(): WriteAttempt {
  let open: { body: string; operationId: string } | undefined
  return {
    get uncertain() { return open !== undefined },
    async send(body, send) {
      const repeat = open !== undefined
      const content = JSON.stringify(body)
      const operationId = open?.body === content ? open.operationId : crypto.randomUUID()
      try {
        const result = await sendWrite(() => send({ ...body, operationId }), repeat)
        open = undefined
        return result
      } catch (failure) {
        if (!refused(failure)) open = { body: content, operationId }
        throw failure
      }
    },
    settle() { open = undefined },
  }
}
