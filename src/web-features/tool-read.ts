import { useEffect, useEffectEvent, useMemo, useSyncExternalStore } from "react"
import { GatewayError, errorMessage } from "./errors.ts"

type Read<T> = (signal: AbortSignal) => Promise<T>
type Snapshot<T> = { status: "idle" | "loading" | "ready" | "failed"; data?: T; error?: GatewayError }
type ReadOptions = { revision?: number; keepLastOn?: (error: GatewayError) => boolean }
const idle: Snapshot<never> = { status: "idle" }

export function createToolRead<T>() {
  let snapshot: Snapshot<T> = idle
  let controller: AbortController | undefined
  const listeners = new Set<() => void>()

  function publish(next: Snapshot<T>) {
    snapshot = next
    for (const listener of listeners) listener()
  }

  function cancel() {
    const current = controller
    controller = undefined
    current?.abort()
  }

  return {
    getSnapshot: () => snapshot,
    subscribe(listener: () => void) {
      listeners.add(listener)
      return () => { listeners.delete(listener) }
    },
    cancel,
    async load(read: Read<T>, options?: ReadOptions, scope?: AbortSignal): Promise<Snapshot<T> | undefined> {
      if (scope?.aborted) return
      cancel()
      const current = new AbortController()
      controller = current
      const before = snapshot
      const previous = before.data
      function cancelScopedRead() {
        if (controller !== current) return
        cancel()
        const settled = previous === undefined ? idle : { status: "ready" as const, data: previous }
        publish(before.status === "loading" ? settled : before)
      }
      scope?.addEventListener("abort", cancelScopedRead, { once: true })
      publish({ status: "loading", data: previous })
      try {
        const data = await read(current.signal)
        if (current.signal.aborted) return
        publish({ status: "ready", data })
      } catch (failure) {
        if (current.signal.aborted) return
        if (failure instanceof Error && failure.name === "AbortError") {
          publish(previous === undefined ? idle : { status: "ready", data: previous })
          return
        }
        const error = failure instanceof GatewayError ? failure
          : new GatewayError("transport", errorMessage(failure, "Epic could not load data."), { cause: failure })
        publish({ status: "failed", error, data: options?.keepLastOn?.(error) ? previous : undefined })
      } finally {
        scope?.removeEventListener("abort", cancelScopedRead)
        if (controller === current) controller = undefined
      }
      return snapshot
    },
    update(next: T | ((current?: T) => T | undefined)) {
      const data = typeof next === "function" ? (next as (current?: T) => T | undefined)(snapshot.data) : next
      if (data === undefined) return
      cancel()
      publish({ status: "ready", data })
    },
  }
}

export function useToolRead<T>(key: readonly unknown[] | null, read: Read<T>, options?: ReadOptions) {
  const scope = key === null ? null : JSON.stringify(key)
  // biome-ignore lint/correctness/useExhaustiveDependencies(scope): Each read key owns an independent snapshot and request.
  const store = useMemo(() => createToolRead<T>(), [scope])
  const snapshot = useSyncExternalStore(store.subscribe, store.getSnapshot)
  const load = useEffectEvent(() => { void store.load(read, options) })
  const revision = options?.revision
  // biome-ignore lint/correctness/useExhaustiveDependencies(revision): An explicit refresh reruns the read with the same scope.
  useEffect(() => {
    if (scope !== null) load()
    return store.cancel
  }, [scope, store, revision])

  const refresh = (signal?: AbortSignal) => scope === null ? Promise.resolve(undefined) : store.load(read, options, signal)
  return { ...snapshot, update: store.update, refresh, reload: () => { void refresh() } }
}
