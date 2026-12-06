import { useCallback, useEffect, useRef, useState } from "react"

export function useQuickviewDetail<T>(id: string | undefined, missingRevision: string | undefined,
  readDetail: (kind: "Finding", id: string, signal?: AbortSignal) => Promise<T>) {
  const [error, setError] = useState("")
  const load = useRef<((external?: AbortSignal) => { result: Promise<T>; signal: AbortSignal }) | null>(null)
  const observed = useRef<{ missingRevision?: string } | null>(null)

  useEffect(() => {
    if (!id) return
    let currentRead: AbortController | undefined
    load.current = (external?: AbortSignal) => {
      currentRead?.abort()
      const controller = new AbortController()
      currentRead = controller
      const signal = external ? AbortSignal.any([controller.signal, external]) : controller.signal
      const result = readDetail("Finding", id, signal).then(receipts => {
        if (!signal.aborted) setError("")
        return receipts
      })
      return { result, signal }
    }
    return () => {
      currentRead?.abort()
      load.current = null
      observed.current = null
    }
  }, [id, readDetail])

  const retryEvidence = useCallback(() => {
    const read = load.current?.()
    if (!read) return
    setError("")
    void read.result.catch(failure => {
      if (!read.signal.aborted) setError(failure instanceof Error ? failure.message : "Could not load evidence.")
    })
  }, [])

  // biome-ignore lint/correctness/useExhaustiveDependencies(id): A different Finding needs an initial read even without a missing revision.
  // biome-ignore lint/correctness/useExhaustiveDependencies(readDetail): The setup effect resets the read when its gateway changes.
  useEffect(() => {
    if (!load.current) return
    const previous = observed.current
    observed.current = { missingRevision }
    if (previous && (!missingRevision || missingRevision === previous.missingRevision)) return
    retryEvidence()
  }, [id, readDetail, missingRevision, retryEvidence])

  const retryDetail = useCallback(async (signal?: AbortSignal) => {
    const read = load.current?.(signal)
    if (!read) return
    const detail = await read.result
    if (!read.signal.aborted) setError("")
    return detail
  }, [])
  return { error, retryDetail, retryEvidence }
}
