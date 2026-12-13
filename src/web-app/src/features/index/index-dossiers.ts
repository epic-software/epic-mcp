import { useCallback, useMemo, useRef, useState } from "react"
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

  const read = useCallback(async (index: IndexScope, scope: AbortSignal) => {
    if (scope.aborted) return
    const key = indexKey(index)
    const unavailable = (message: string) => setGroups(current => new Map(current).set(key, { state: "unavailable", message }))
    if (offer?.refusal !== undefined) return unavailable(offer.refusal)
    reads.current.get(key)?.abort()
    const request = new AbortController()
    reads.current.set(key, request)
    const signal = AbortSignal.any([scope, request.signal])
    setGroups(current => current.get(key)?.state === "ready" ? current : new Map(current).set(key, { state: "loading" }))
    function settle(result: IndexDossiers) {
      if (!signal.aborted) setGroups(current => new Map(current).set(key, result))
    }
    try {
      const list = () => call("dossiers", { workspaceId: index.workspaceId, shortKey: index.shortKey }, signal)
      const answer = offer ? await offer.ask(list, signal) : { asked: true as const, value: await list() }
      if (answer.asked) settle({ state: "ready", dossiers: answer.value.dossiers })
      else if (offer?.refusal !== undefined) unavailable(offer.refusal)
    } catch (failure) {
      if (offer?.refusal !== undefined) unavailable(offer.refusal)
      else settle({ state: "failed", error: failure instanceof Error ? failure.message : "Could not load dossiers." })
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

  return { groups, read, remember }
}
