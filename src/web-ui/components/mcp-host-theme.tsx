import { useCallback, useEffect, useState, type ReactNode } from "react"
import { applyHostStyleVariables, type App, type McpUiHostContext } from "@modelcontextprotocol/ext-apps"
import { ThemeProvider } from "./theme-provider"

export function useMcpHostContext(app: Pick<App, "getHostContext" | "addEventListener" | "removeEventListener">) {
  const [host, setHost] = useState(() => app.getHostContext())
  const update = useCallback((change: McpUiHostContext) => setHost(current => ({ ...current, ...change })), [])
  useEffect(() => {
    setHost(app.getHostContext())
    app.addEventListener("hostcontextchanged", update)
    return () => app.removeEventListener("hostcontextchanged", update)
  }, [app, update])
  return [host, update] as const
}

export function McpHostTheme({ host, children }: { host?: McpUiHostContext; children: ReactNode }) {
  const variables = host?.styles?.variables
  useEffect(() => {
    if (variables) applyHostStyleVariables(variables)
  }, [variables])
  return <ThemeProvider hostTheme={host?.theme}>{children}</ThemeProvider>
}
