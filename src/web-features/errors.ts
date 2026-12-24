/**
 * How a gateway call failed, in the terms that every transport shares.
 * `rejected`: the server refused the request, or could not confirm a write.
 * `write-rejected`: the server says that the write did not happen.
 * `invalid-response`: the answer does not have the agreed shape, or belongs to another request.
 * `host-refused`: the application around the view did not pass the request on. Only an embedded view has such a host.
 * `transport`: the request or its answer was lost.
 */
export type FailureKind = "rejected" | "write-rejected" | "invalid-response" | "host-refused" | "transport"

/** What the server knows about a write that failed. `Unknown` asks for a check before another attempt. */
export type WriteOutcome = "Rejected" | "NotCommitted" | "Unknown"

/** The one error a feature view decides by. An adapter turns every failure of its transport into it. */
export class GatewayError extends Error {
  readonly kind: FailureKind
  readonly code: string | undefined
  readonly writeOutcome: WriteOutcome | undefined
  /** What the failure is about, when the server names it. A caller decides by this name and never by the words of the message, which can be those of a host. */
  readonly member: string | undefined

  constructor(kind: FailureKind, message: string, options?: ErrorOptions & { code?: string; writeOutcome?: WriteOutcome; member?: string }) {
    super(message, options)
    this.name = "GatewayError"
    this.kind = kind
    this.code = options?.code
    this.writeOutcome = options?.writeOutcome
    this.member = options?.member
  }
}

export function errorMessage(failure: unknown, fallback: string) {
  return failure instanceof Error ? failure.message : fallback
}
