import { createContext, useCallback, useContext, useEffect, useMemo, useRef, useState, type SetStateAction } from "react"
import type { App } from "@modelcontextprotocol/ext-apps"

export async function callDesigner<T>(app: App, name: string, args: Record<string, unknown>, signal?: AbortSignal): Promise<T> {
  const response = await app.callServerTool({ name, arguments: args }, { signal })
  if (response.isError || !response.structuredContent) {
    throw new DesignerToolError(response.content.find(block => block.type === "text")?.text ?? "Designer could not complete the request.")
  }
  return response.structuredContent as T
}

class DesignerToolError extends Error {}

type Load<T> = { data: T; error?: never } | { data?: never; error: string }

export const DesignerRefreshContext = createContext(0)

export function useDesignerData<T>(app: App, name: string, args: Record<string, unknown> = {},
  { enabled = true, retainOnUnavailable = false } = {}) {
  const request = JSON.stringify(args)
  const scope = useMemo(() => ({ app, name, request }), [app, name, request])
  const [snapshot, setSnapshot] = useState<{ scope: typeof scope; result?: Load<T>; refreshError?: string }>()
  const refresh = useContext(DesignerRefreshContext)
  const currentRead = useRef<{ scope: typeof scope; controller: AbortController }>(null)

  useEffect(() => {
    if (!enabled) return
    const controller = new AbortController()
    currentRead.current = { scope, controller }
    void callDesigner<T>(scope.app, scope.name, JSON.parse(scope.request), controller.signal).then(data => {
      if (!controller.signal.aborted) setSnapshot({ scope, result: { data } })
    }).catch((failure: unknown) => {
      if (controller.signal.aborted) return
      const error = failure instanceof Error ? failure.message : "Designer could not load data."
      // A transport or storage outage can leave the scope intact. A tool rejection can revoke it.
      const unavailable = !(failure instanceof DesignerToolError) || error.startsWith("MOD101:")
      setSnapshot(current => {
        const previous = current?.scope === scope ? current.result : undefined
        if (retainOnUnavailable && unavailable && previous?.data !== undefined) {
          return { scope, result: previous, refreshError: error }
        }
        return { scope, result: { error } }
      })
    })
    return () => {
      controller.abort()
      if (currentRead.current?.controller === controller) currentRead.current = null
    }
  }, [scope, enabled, retainOnUnavailable, refresh])

  const updateResult = useCallback((value: SetStateAction<Load<T> | undefined>) => {
    const read = currentRead.current
    if (read?.scope !== scope) return
    read.controller.abort()
    setSnapshot(current => ({ scope, result: typeof value === "function" ? value(current?.scope === scope ? current.result : undefined) : value }))
  }, [scope])

  const visible = enabled && snapshot?.scope === scope ? snapshot : undefined
  return [visible?.result, updateResult, visible?.refreshError] as const
}
