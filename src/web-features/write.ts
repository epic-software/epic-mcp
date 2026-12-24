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
