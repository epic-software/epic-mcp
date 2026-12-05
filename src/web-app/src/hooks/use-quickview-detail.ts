import { useCallback, useEffect, useRef, useState } from "react"

export function useQuickviewDetail<T>(id: string | undefined, readDetail: (kind: "Finding", id: string, signal?: AbortSignal) => Promise<T>) {
  const [error, setError] = useState("")
  const retry = useRef<((signal?: AbortSignal) => Promise<T>) | null>(null)

  useEffect(() => {
    if (!id) return
    let currentRead: AbortController | undefined
    const load = (external?: AbortSignal) => {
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
    retry.current = signal => load(signal).result
    setError("")
    const { result, signal } = load()
    void result.catch(failure => {
      if (!signal.aborted) setError(failure instanceof Error ? failure.message : "Could not load evidence.")
    })
    return () => {
      currentRead?.abort()
      retry.current = null
    }
  }, [id, readDetail])

  const retryDetail = useCallback(async (signal?: AbortSignal) => retry.current?.(signal), [])
  return { error, retryDetail }
}
