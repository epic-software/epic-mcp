import { useEffect, useRef, useState } from "react"
import { applyHostStyleVariables, type McpUiHostContext } from "@modelcontextprotocol/ext-apps"
import { useApp } from "@modelcontextprotocol/ext-apps/react"

import { ModelContextProvider } from "@epic/web-ui/components/model-context"
import { ThemeProvider } from "@epic/web-ui/components/theme-provider"
import { Alert, AlertDescription } from "@epic/web-ui/components/alert"
import { Button } from "@epic/web-ui/components/button"
import { viewIds } from "@epic/web-ui/router"
import { createScope, type Scope } from "@epic/web-ui/scope"
import { EpicShell } from "./epic-shell"
import { readEpicLaunch, toolError, type EpicLaunch } from "./launch"
import { provideLaunchReads, type LaunchReads } from "./launch-reads"
import { createShellScopes, type ShellScopes } from "./scopes"

type Launch = LaunchReads & { entry: EpicLaunch; revision: number; scopes: ShellScopes }

function ReadTime({ at }: { at: string }) {
  return <time dateTime={at}>{new Date(at).toLocaleString(undefined, { dateStyle: "medium", timeStyle: "short" })}</time>
}

/** Only a client that does not run the app's calls gets a notice, and only when the launch gave the app another way to read. */
function clientNotice({ answersReadAt, readsHost }: Pick<Launch, "answersReadAt" | "readsHost">) {
  if (readsHost) return <Alert role="status"><AlertDescription>
    This client does not offer Epic its tools. Epic reads connected indexes from the host itself.
    {answersReadAt !== undefined && <> Local indexes show what Epic read at <ReadTime at={answersReadAt} />.</>}
    {" "}Changes need a request in the chat.
  </AlertDescription></Alert>
  if (answersReadAt === undefined) return undefined
  return <Alert role="status"><AlertDescription>
    This client does not offer Epic its tools, so Epic cannot load data itself. The opening page shows what Epic read
    at <ReadTime at={answersReadAt} />.
    Other pages and newer data need a request in the chat.
  </AlertDescription></Alert>
}

export function ConnectEpic() {
  const [launch, setLaunch] = useState<Launch>()
  const launchScope = useRef<Scope>(undefined)
  const [launchError, setLaunchError] = useState("")
  const [host, setHost] = useState<McpUiHostContext>()
  const [displayError, setDisplayError] = useState("")
  const requestedFullscreen = useRef(false)
  const { app, isConnected, error } = useApp({
    appInfo: { name: "epic", title: "Epic", version: "1.0.0" },
    capabilities: { availableDisplayModes: ["inline", "fullscreen"] },
    strict: true,
    onAppCreated(app) {
      app.addEventListener("toolresult", result => {
        const reads = provideLaunchReads(app, result._meta)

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
        setLaunch(current => ({ ...reads, entry, revision: (current?.revision ?? 0) + 1, scopes }))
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
      displayControl={<>{display}{displayError && <p role="status">{displayError}</p>}</>}
      notice={clientNotice(launch)} />
  </ModelContextProvider></ThemeProvider>
}
