import { createContext, useCallback, useContext, useEffect, useMemo, useRef, useState, type SetStateAction } from "react"
import { parseToolResult } from "@epic/web-ui/payload"
import type { App } from "@modelcontextprotocol/ext-apps"
import { designerParsers, type DesignerResults } from "./designer-payloads.ts"

type DesignerTool = keyof DesignerResults

// The parser of the tool is the only way server data gets its type. A result of another shape is an ordinary
// error, not a DesignerToolError: the tool did not reject the request.
export async function callDesigner<K extends DesignerTool>(app: Pick<App, "callServerTool">, name: K, args: Record<string, unknown>,
  signal?: AbortSignal): Promise<DesignerResults[K]> {
  const response = await app.callServerTool({ name, arguments: args }, { signal })
  if (response.isError) {
    throw new DesignerToolError(response.content.find(block => block.type === "text")?.text ?? "Designer could not complete the request.")
  }
  if (!response.structuredContent) throw new Error("Designer could not complete the request.")
  return parseToolResult(name, designerParsers[name], response.structuredContent)
}

class DesignerToolError extends Error {}

type Load<T> = { data: T; error?: never } | { data?: never; error: string }

export const DesignerRefreshContext = createContext(0)

export function useDesignerData<K extends DesignerTool>(app: App, name: K, args: Record<string, unknown> = {},
  { enabled = true, retainOnUnavailable = false } = {}) {
  const request = JSON.stringify(args)
  const scope = useMemo(() => ({ app, name, request }), [app, name, request])
  const [snapshot, setSnapshot] = useState<{ scope: typeof scope; result?: Load<DesignerResults[K]>; refreshError?: string }>()
  const refresh = useContext(DesignerRefreshContext)
  const currentRead = useRef<{ scope: typeof scope; controller: AbortController }>(null)

  // biome-ignore lint/correctness/useExhaustiveDependencies(refresh): An explicit Designer refresh reloads the current scope.
  useEffect(() => {
    if (!enabled) return
    const controller = new AbortController()
    currentRead.current = { scope, controller }
    void callDesigner(scope.app, scope.name, JSON.parse(scope.request), controller.signal).then(data => {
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

  const updateResult = useCallback((value: SetStateAction<Load<DesignerResults[K]> | undefined>) => {
    const read = currentRead.current
    if (read?.scope !== scope) return
    read.controller.abort()
    setSnapshot(current => ({ scope, result: typeof value === "function" ? value(current?.scope === scope ? current.result : undefined) : value }))
  }, [scope])

  const visible = enabled && snapshot?.scope === scope ? snapshot : undefined
  return [visible?.result, updateResult, visible?.refreshError] as const
}
