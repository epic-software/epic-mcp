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

// The refusals of the Epic server that can pass: storage or its host is unavailable (MOD101), the data changed during the read
// (MOD105) and too many requests (MOD107) pass by themselves, and no access (MOD106) passes when the person signs in or is given
// access outside the view, which is what its message asks for. They have the kind `rejected`, like the refusals that stay.
const passing: ReadonlySet<string | undefined> = new Set(["MOD101", "MOD105", "MOD106", "MOD107"])

/**
 * Whether the same read can succeed when a person asks again. A lost request and an unusable answer can. A refusal of the server
 * can only when its code says that the cause can pass, and a refusal of the application around the view cannot.
 */
export function retryHelps({ kind, code }: GatewayError) {
  return kind === "transport" || kind === "invalid-response" || (kind === "rejected" && passing.has(code))
}

export function errorMessage(failure: unknown, fallback: string) {
  return failure instanceof Error ? failure.message : fallback
}
