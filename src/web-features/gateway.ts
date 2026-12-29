/** What a caller may add to any gateway call. */
export interface CallOptions {
  /** Ends the call. It then rejects with the reason of the signal, an `AbortError` by default, and sends nothing more. */
  signal?: AbortSignal
}
