import { createContext, useCallback, useContext } from "react"
import type { GatewayError } from "../errors.ts"
import { useToolRead } from "../tool-read.ts"

type Load<T> = { data: T; error?: never } | { data?: never; error: string }

export const DesignerRefreshContext = createContext(0)

/** A temporary read failure leaves an existing editing context usable. */
export function designerReadUnavailable(error: GatewayError) {
  return error.code === "MOD101" || error.kind === "transport" || error.kind === "host-refused" || error.kind === "invalid-response"
}

/** Reads again when the key changes or the person refreshes Designer. */
export function useDesignerData<T>(key: readonly [operation: string, request: object], load: (signal: AbortSignal) => Promise<T>,
  { enabled = true, retainOnUnavailable = false } = {}) {
  const refresh = useContext(DesignerRefreshContext)
  const read = useToolRead(enabled ? ["designer", ...key] : null, load, {
    revision: refresh,
    keepLastOn: error => retainOnUnavailable && designerReadUnavailable(error),
  })
  const updateResult = useCallback((value: { data: T } | ((current: { data: T } | undefined) => { data: T })) => {
    read.update(current => {
      const next = typeof value === "function" ? value(current === undefined ? undefined : { data: current }) : value
      return next.data
    })
  }, [read.update])
  const result: Load<T> | undefined = read.data !== undefined
    ? { data: read.data } : read.error ? { error: read.error.message } : undefined
  return [result, updateResult, read.data !== undefined ? read.error?.message : undefined, read.error] as const
}
