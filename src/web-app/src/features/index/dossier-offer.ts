import { ToolError } from "../../tools/tool-client.ts"

/** Local Epic names a refusal of an operation that the host does not offer. The words of the message decide nothing. */
function dossiersNotOffered(failure: unknown): failure is ToolError {
  return failure instanceof ToolError && failure.member === "operation" && failure.code === "MOD103"
}

type OfferedRead<T> = { asked: true; value: T } | { asked: false }

/**
 * Decides whether a page still asks a storage for dossiers. The first read runs alone and the others wait for what
 * it tells, so a host that offers no dossiers costs one refused read and not one for each index on the page. After
 * that refusal no read is sent for as long as this object lives, which is until the page is opened again.
 */
export function createDossierOffer() {
  let refusal: string | undefined
  let offered = false
  // Settles with true when the first read told something or failed for a reason of its own, with false when it was cancelled.
  let first: Promise<boolean> | undefined

  async function observe<T>(read: () => Promise<T>): Promise<OfferedRead<T>> {
    try {
      const value = await read()
      offered = true
      return { asked: true, value }
    } catch (failure) {
      if (dossiersNotOffered(failure)) refusal = failure.message
      throw failure
    }
  }

  return {
    /** The message of the host that offers no dossiers, once a read was refused with it. */
    get refusal() { return refusal },

    /** Runs a dossier read, or does not when the host said it offers none. A read that is refused that way still throws. */
    async ask<T>(read: () => Promise<T>, signal?: AbortSignal): Promise<OfferedRead<T>> {
      for (;;) {
        if (refusal !== undefined) return { asked: false }
        if (offered) return observe(read)
        if (!first) break
        const told = await first
        if (signal?.aborted) return { asked: false }
        // A first read that failed in another way says nothing about dossiers, and the others must not queue behind a host that is down.
        if (told) return refusal !== undefined ? { asked: false } : observe(read)
      }
      let settle = (_told: boolean) => {}
      const mine = new Promise<boolean>(resolve => { settle = resolve })
      first = mine
      let told = true
      try {
        return await observe(read)
      } catch (failure) {
        told = !signal?.aborted
        throw failure
      } finally {
        if (first === mine) first = undefined
        settle(told)
      }
    },
  }
}
