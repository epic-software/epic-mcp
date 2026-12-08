import { useCallback, useRef, useState } from "react"
import type { DossierEntry } from "./dossier-model"
import type { IndexGateway } from "./gateway"
import { indexKey, type IndexScope } from "./index-navigation"

export type IndexDossiers = { state: "loading" } | { state: "failed"; error: string } | { state: "ready"; dossiers: DossierEntry[] }

/** Keeps visible lists and committed edits consistent when reads overlap. */
export function useIndexDossiers(call: IndexGateway["call"]) {
  const [groups, setGroups] = useState<ReadonlyMap<string, IndexDossiers>>(() => new Map())
  const reads = useRef(new Map<string, AbortController>())

  const read = useCallback(async (index: IndexScope, scope: AbortSignal) => {
    if (scope.aborted) return
    const key = indexKey(index)
    reads.current.get(key)?.abort()
    const request = new AbortController()
    reads.current.set(key, request)
    const signal = AbortSignal.any([scope, request.signal])
    setGroups(current => current.get(key)?.state === "ready" ? current : new Map(current).set(key, { state: "loading" }))
    function settle(result: IndexDossiers) {
      if (!signal.aborted) setGroups(current => new Map(current).set(key, result))
    }
    try {
      const { dossiers } = await call("dossiers", { workspaceId: index.workspaceId, shortKey: index.shortKey }, signal)
      settle({ state: "ready", dossiers })
    } catch (failure) {
      settle({ state: "failed", error: failure instanceof Error ? failure.message : "Could not load dossiers." })
    } finally {
      if (reads.current.get(key) === request) reads.current.delete(key)
    }
  }, [call])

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
