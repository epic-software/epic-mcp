import { createContext, useCallback, useContext, type SetStateAction } from "react"
import { createToolClient, type ToolBridge } from "@epic/web-ui/tools"
import { useToolRead } from "@epic/web-ui/tool-read"
import { designerParsers, type DesignerResults } from "./designer-payloads.ts"

type DesignerTool = keyof DesignerResults
type Load<T> = { data: T; error?: never } | { data?: never; error: string }

export const DesignerRefreshContext = createContext(0)

export function callDesigner<K extends DesignerTool>(app: ToolBridge, name: K, args: Record<string, unknown>,
  signal?: AbortSignal): Promise<DesignerResults[K]> {
  return createToolClient(app).call(name, args, designerParsers[name], { signal })
}

export function useDesignerData<K extends DesignerTool>(app: ToolBridge, name: K, args: Record<string, unknown> = {},
  { enabled = true, retainOnUnavailable = false } = {}) {
  const refresh = useContext(DesignerRefreshContext)
  const read = useToolRead(enabled ? [name, args] : null, signal => callDesigner(app, name, args, signal), {
    revision: refresh,
    keepLastOn: error => retainOnUnavailable && (error.code === "MOD101" || error.kind === "transport"),
  })
  const updateResult = useCallback((value: SetStateAction<Load<DesignerResults[K]> | undefined>) => {
    read.update(current => {
      const next = typeof value === "function" ? value(current === undefined ? undefined : { data: current }) : value
      return next?.data ?? current
    })
  }, [read.update])
  const result: Load<DesignerResults[K]> | undefined = read.data !== undefined
    ? { data: read.data } : read.error ? { error: read.error.message } : undefined
  return [result, updateResult, read.data !== undefined ? read.error?.message : undefined] as const
}
