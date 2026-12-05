import { createToolClient, type ToolBridge } from "@epic/web-ui/tools"
import type { Parser } from "@epic/web-ui/payload"

export function workspaceToolClient(bridge: ToolBridge, workspaceId?: string) {
  const client = createToolClient(bridge)
  function call<T>(tool: string, args: Record<string, unknown>, parse: Parser<T>, signal?: AbortSignal) {
    return client.call(tool, args, parse, { signal })
  }
  function scoped<T>(tool: string, args: Record<string, unknown>, parse: Parser<T>, signal?: AbortSignal) {
    if (!workspaceId) return Promise.reject(new Error("Select a workspace first."))
    return call(tool, { ...args, workspaceId }, parse, signal)
  }
  return { call, scoped }
}
