import { useCallback, useEffect, useRef, useState } from "react"

export function useQuickviewDetail(id: string | undefined, readDetail: (kind: "Finding", id: string, signal?: AbortSignal) => Promise<void>) {
  const [error, setError] = useState("")
  const retry = useRef<(() => Promise<void>) | null>(null)

  useEffect(() => {
    if (!id) return
    let currentRead: AbortController | undefined
    const load = () => {
      currentRead?.abort()
      const controller = new AbortController()
      currentRead = controller
      const result = readDetail("Finding", id, controller.signal).then(() => {
        if (!controller.signal.aborted) setError("")
      })
      return { result, signal: controller.signal }
    }
    retry.current = () => load().result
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

  const retryDetail = useCallback(async () => { await retry.current?.() }, [])
  return { error, retryDetail }
}
