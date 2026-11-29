import { createContext, useCallback, useContext, useEffect, useRef, useState, type SetStateAction } from "react"
import type { App } from "@modelcontextprotocol/ext-apps"

export async function callDesigner<T>(app: App, name: string, args: Record<string, unknown>, signal?: AbortSignal): Promise<T> {
  const response = await app.callServerTool({ name, arguments: args }, { signal })
  if (response.isError || !response.structuredContent) {
    throw new Error(response.content.find(block => block.type === "text")?.text ?? "Designer could not complete the request.")
  }
  return response.structuredContent as T
}

type Load<T> = { data: T; error?: never } | { data?: never; error: string }

export const DesignerRefreshContext = createContext(0)

export function useDesignerData<T>(app: App, name: string, args: Record<string, unknown> = {}, enabled = true) {
  const [result, setResult] = useState<Load<T>>()
  const refresh = useContext(DesignerRefreshContext)
  const currentRead = useRef<AbortController>(null)
  const request = JSON.stringify(args)

  useEffect(() => {
    if (!enabled) return
    const abort = new AbortController()
    currentRead.current = abort
    void callDesigner<T>(app, name, JSON.parse(request), abort.signal).then(data => {
      if (!abort.signal.aborted) setResult({ data })
    }).catch((error: unknown) => {
      if (!abort.signal.aborted) {
        setResult({ error: error instanceof Error ? error.message : "Designer could not load data." })
      }
    })
    return () => abort.abort()
  }, [app, enabled, name, request, refresh])

  const updateResult = useCallback((value: SetStateAction<Load<T> | undefined>) => {
    currentRead.current?.abort()
    setResult(value)
  }, [])

  return [result, updateResult] as const
}
