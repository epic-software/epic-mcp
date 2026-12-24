import { createContext, useCallback, useContext } from "react"
import type { GatewayError } from "@epic/web-features/errors"
import { useToolRead } from "@epic/web-features/tool-read"
import { createToolClient, type ToolBridge } from "../../tools/tool-client.ts"
import { designerParsers, type DesignerResults } from "./designer-payloads.ts"

type DesignerTool = keyof DesignerResults
type Load<T> = { data: T; error?: never } | { data?: never; error: string }

export const DesignerRefreshContext = createContext(0)

/** A temporary read failure leaves an existing editing context usable. */
export function designerReadUnavailable(error: GatewayError) {
  return error.code === "MOD101" || error.kind === "transport" || error.kind === "host-refused" || error.kind === "invalid-response"
}

export function callDesigner<K extends DesignerTool>(app: ToolBridge, name: K, args: Record<string, unknown>,
  signal?: AbortSignal): Promise<DesignerResults[K]> {
  return createToolClient(app).call(name, args, designerParsers[name], { signal })
}

export function useDesignerData<K extends DesignerTool>(app: ToolBridge, name: K, args: Record<string, unknown> = {},
  { enabled = true, retainOnUnavailable = false } = {}) {
  const refresh = useContext(DesignerRefreshContext)
  const read = useToolRead(enabled ? [name, args] : null, signal => callDesigner(app, name, args, signal), {
    revision: refresh,
    keepLastOn: error => retainOnUnavailable && designerReadUnavailable(error),
  })
  const updateResult = useCallback((value: { data: DesignerResults[K] } | ((current: { data: DesignerResults[K] } | undefined) => { data: DesignerResults[K] })) => {
    read.update(current => {
      const next = typeof value === "function" ? value(current === undefined ? undefined : { data: current }) : value
      return next.data
    })
  }, [read.update])
  const result: Load<DesignerResults[K]> | undefined = read.data !== undefined
    ? { data: read.data } : read.error ? { error: read.error.message } : undefined
  return [result, updateResult, read.data !== undefined ? read.error?.message : undefined, read.error] as const
}
