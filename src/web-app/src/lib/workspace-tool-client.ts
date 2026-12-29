import { createToolClient, type ToolBridge } from "../tools/tool-client.ts"
import type { Parser } from "@epic/web-ui/payload"

// Calls the tools of one registry, which holds the parser of each tool. A tool outside the registry does not compile,
// and a call cannot pass another parser, so the wire test checks the parsers the app uses by reading the registry.
export function workspaceToolClient<P extends Record<string, Parser<unknown>>>(bridge: ToolBridge, parsers: P, workspaceId?: string) {
  const client = createToolClient(bridge)
  // A check compares the parsed result with the request. Its failure reads as an invalid response, like a parser's.
  function call<K extends keyof P & string>(tool: K, args: Record<string, unknown>, signal?: AbortSignal, check?: (result: ReturnType<P[K]>) => void, timeout?: number) {
    const parse = parsers[tool] as Parser<ReturnType<P[K]>>
    return client.call(tool, args, check ? (value, path) => {
      const result = parse(value, path)
      check(result)
      return result
    } : parse, { signal, timeout })
  }
  function scoped<K extends keyof P & string>(tool: K, args: Record<string, unknown>, signal?: AbortSignal, check?: (result: ReturnType<P[K]>) => void, timeout?: number) {
    if (!workspaceId) return Promise.reject(new Error("Select a workspace first."))
    return call(tool, { ...args, workspaceId }, signal, check, timeout)
  }
  return { call, scoped }
}
