import { useCallback, useLayoutEffect, useMemo, useRef, useState } from "react"
import type { DossierEntry } from "./dossier-model"
import { createDossierOffer } from "./dossier-offer.ts"
import type { IndexGateway } from "./gateway"
import { indexKey, type IndexScope } from "./index-navigation.ts"

/** `unavailable` holds the message of a host that offers no dossiers. The page shows it once, not for each index. */
export type IndexDossiers = { state: "loading" } | { state: "failed"; error: string } | { state: "ready"; dossiers: DossierEntry[] }
  | { state: "unavailable"; message: string }

/**
 * Keeps visible lists and committed edits consistent when reads overlap. With `askOnce`, for a storage that may not
 * offer dossiers, the first list is read alone, and after the refusal that says so no list is read again.
 */
export function useIndexDossiers(call: IndexGateway["call"], askOnce = false) {
  const [groups, setGroups] = useState<ReadonlyMap<string, IndexDossiers>>(() => new Map())
  const reads = useRef(new Map<string, AbortController>())
  // biome-ignore lint/correctness/useExhaustiveDependencies(call): What a storage offers is known for the gateway that was asked.
  const offer = useMemo(() => askOnce ? createDossierOffer() : undefined, [askOnce, call])
  const shown = useRef(groups)
  useLayoutEffect(() => { shown.current = groups })
  /** The state of the list of the index as shown, or undefined when it was never asked for. */
  const stateOf = useCallback((index: IndexScope) => shown.current.get(indexKey(index))?.state, [])

  /**
   * A `quiet` read is a background re-read. It leaves a read in flight alone. For a list that is shown it shows no
   * progress, keeps the list when it fails, is not sent when `latest` already says that another read started after it,
   * and shows its answer only while `latest` still says so. For a list that is not shown, such as that of an index the
   * re-read found, it settles as the foreground does, so the index ends with its list or with a failure to try again.
   * Settles with the failure that the read met, if any.
   */
  const read = useCallback(async (index: IndexScope, scope: AbortSignal,
    { quiet = false, latest = () => true }: { quiet?: boolean; latest?: () => boolean } = {}): Promise<unknown> => {
    if (scope.aborted) return
    const key = indexKey(index)
    const unavailable = (message: string) => setGroups(current => new Map(current).set(key, { state: "unavailable", message }))
    if (offer?.refusal !== undefined) return unavailable(offer.refusal)
    if (quiet && reads.current.has(key)) return
    const keep = quiet && shown.current.get(key)?.state === "ready"
    if (keep && !latest()) return
    reads.current.get(key)?.abort()
    const request = new AbortController()
    reads.current.set(key, request)
    const signal = AbortSignal.any([scope, request.signal])
    // A quiet read shows no progress: a list or a failure stays shown until its answer, and an index without either shows loading already.
    if (!quiet) setGroups(current => current.get(key)?.state === "ready" ? current : new Map(current).set(key, { state: "loading" }))
    function settle(result: IndexDossiers) {
      if (!signal.aborted && (!keep || latest())) setGroups(current => new Map(current).set(key, result))
    }
    try {
      const list = () => call("dossiers", { workspaceId: index.workspaceId, shortKey: index.shortKey }, signal)
      const answer = offer ? await offer.ask(list, signal) : { asked: true as const, value: await list() }
      if (answer.asked) settle({ state: "ready", dossiers: answer.value.dossiers })
      else if (offer?.refusal !== undefined) unavailable(offer.refusal)
    } catch (failure) {
      if (offer?.refusal !== undefined) unavailable(offer.refusal)
      else if (!keep) settle({ state: "failed", error: failure instanceof Error ? failure.message : "Could not load dossiers." })
      return failure
    } finally {
      if (reads.current.get(key) === request) reads.current.delete(key)
    }
  }, [call, offer])

  const remember = useCallback((index: IndexScope, saved: DossierEntry) => {
    const key = indexKey(index)
    reads.current.get(key)?.abort()
    setGroups(current => {
      const group = current.get(key)
      const entries = group?.state === "ready" ? group.dossiers.filter(entry => entry.id !== saved.id) : []
      return new Map(current).set(key, { state: "ready", dossiers: [...entries, saved]
        .sort((left, right) => left.title.localeCompare(right.title)) })
    })
  }, [])

  /** Shows the list of the index as failed with `message`, as a read that was not sent because it could not succeed. */
  const fail = useCallback((index: IndexScope, message: string) => {
    setGroups(current => new Map(current).set(indexKey(index), { state: "failed", error: message }))
  }, [])

  return { groups, read, remember, stateOf, fail }
}
