import { useEffect, useRef, useState } from "react"
import { applyHostStyleVariables, type McpUiHostContext } from "@modelcontextprotocol/ext-apps"
import { useApp } from "@modelcontextprotocol/ext-apps/react"

import { ModelContextProvider } from "@epic/web-ui/components/model-context"
import { ThemeProvider } from "@epic/web-ui/components/theme-provider"
import { Button } from "@epic/web-ui/components/button"
import { navigateHash, useHash, viewIds } from "@epic/web-ui/router"
import { createScope, type Scope } from "@epic/web-ui/scope"
import { EpicShell } from "./epic-shell"
import { openPageNotification, pageChangedNotification, readEpicLaunch, toolError, type EpicLaunch } from "./launch"
import { createShellScopes, type ShellScopes } from "./scopes"

export function ConnectEpic() {
  const [launch, setLaunch] = useState<{ entry: EpicLaunch; revision: number; scopes: ShellScopes }>()
  const launchScope = useRef<Scope>(undefined)
  const [launchError, setLaunchError] = useState("")
  const [host, setHost] = useState<McpUiHostContext>()
  const [displayError, setDisplayError] = useState("")
  const requestedFullscreen = useRef(false)
  const page = useHash()
  // The shell opens a page the host asks for, through its draft guard. Without a shell there is no draft to guard.
  const openPage = useRef<(page: string) => void>(navigateHash)
  const { app, isConnected, error } = useApp({
    appInfo: { name: "epic", title: "Epic", version: "1.0.0" },
    capabilities: { availableDisplayModes: ["inline", "fullscreen"] },
    strict: true,
    onAppCreated(app) {
      app.fallbackNotificationHandler = async ({ method, params }) => {
        if (method === openPageNotification && typeof params?.page === "string") openPage.current(params.page)
      }
      app.addEventListener("toolresult", result => {
        const entry = !result.isError && readEpicLaunch(result.structuredContent)
        // A launch from the host replaces the shell, so it ends everything the previous launch held.
        launchScope.current?.end()
        launchScope.current = undefined
        if (!entry) {
          setLaunchError(result.isError ? toolError(result) : "Epic did not return an app entry.")
          return
        }
        const scope = createScope()
        launchScope.current = scope
        // The scopes below the launch are made here too. No render makes a scope, so neither StrictMode
        // nor a retry after a render error can leave a second set behind.
        const scopes = createShellScopes(scope, viewIds)
        setLaunch(current => ({ entry, revision: (current?.revision ?? 0) + 1, scopes }))
        setLaunchError("")
      })
    },
  })
  useEffect(() => {
    if (!app || !isConnected) return
    const update = (change: McpUiHostContext) => setHost(current => ({ ...current, ...change }))
    const context = app.getHostContext()
    if (context) update(context)
    app.addEventListener("hostcontextchanged", update)
    return () => app.removeEventListener("hostcontextchanged", update)
  }, [app, isConnected])

  useEffect(() => {
    if (host?.styles?.variables) applyHostStyleVariables(host.styles.variables)
  }, [host?.styles?.variables])

  useEffect(() => {
    if (app && isConnected) app.notification({ method: pageChangedNotification, params: { page } }).catch(() => {})
  }, [app, isConnected, page])

  useEffect(() => {
    if (!app || requestedFullscreen.current) return
    if (host?.displayMode === "fullscreen") { requestedFullscreen.current = true; return }
    if (host?.displayMode !== "inline" || !host.availableDisplayModes?.includes("fullscreen")) return
    requestedFullscreen.current = true
    void app.requestDisplayMode({ mode: "fullscreen" }).then(({ mode }) => {
      setHost(current => ({ ...current, displayMode: mode }))
    }, () => {
      // The manual control remains available if the host requires a click.
    })
  }, [app, host])

  if (error) return <p className="p-6" role="alert">Could not connect to Epic: {error.message}</p>
  if (launchError) return <p className="p-6" role="alert">{launchError}</p>
  if (!isConnected || !app || !launch) return <p className="p-6" role="status">Opening Epic...</p>
  const nextMode = host?.displayMode === "fullscreen" ? "inline" : "fullscreen"
  const display = host?.availableDisplayModes?.includes(nextMode) && <Button variant="ghost" size="sm" onClick={async () => {
    setDisplayError("")
    try {
      const result = await app.requestDisplayMode({ mode: nextMode })
      setHost(current => ({ ...current, displayMode: result.mode }))
    } catch { setDisplayError("The host could not change the display mode.") }
  }}>{nextMode === "fullscreen" ? "Fullscreen" : "Exit fullscreen"}</Button>

  return <ThemeProvider hostTheme={host?.theme}><ModelContextProvider app={app}>
    <EpicShell key={launch.revision} launch={launch.entry} scopes={launch.scopes} bridge={app}
      addressPage={launch.revision === 1 ? page : undefined} openPage={openPage}
      displayControl={<>{display}{displayError && <p role="status">{displayError}</p>}</>} />
  </ModelContextProvider></ThemeProvider>
}
