import { useEffect, useState } from "react"

export function useQuickviewDetail(id: string | undefined, readDetail: (kind: "Finding", id: string, signal?: AbortSignal) => Promise<void>) {
  const [error, setError] = useState("")

  useEffect(() => {
    if (!id) return
    const controller = new AbortController()
    setError("")
    void readDetail("Finding", id, controller.signal).catch(failure => {
      if (!controller.signal.aborted) setError(failure instanceof Error ? failure.message : "Could not load evidence.")
    })
    return () => controller.abort()
  }, [id, readDetail])

  return error
}
