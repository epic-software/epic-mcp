import { useState } from "react"
import { createRoot } from "react-dom/client"
import { Backlog, useBacklogCatalog, type BacklogLocation } from "@epic/web-features/backlog"
import { createBacklogMemory } from "@epic/web-features/backlog/memory"
import { GatewayError } from "@epic/web-features/errors"
import { HostCapabilitiesProvider, type HostCapabilities } from "@epic/web-features/host"
import { ThemeProvider } from "@epic/web-ui/components/theme-provider"
import "../../src/index.css"

// The shared view on the in-memory gateway: no widget shell, no host and no bridge.
const params = new URLSearchParams(location.search)
const gateway = createBacklogMemory()
const opened: { slot: string; part: unknown }[] = []
const host: HostCapabilities = params.has("host") ? {
  reportOpen: (slot, part) => {
    opened.push({ slot, part })
    return () => { opened.push({ slot, part: null }) }
  },
} : {}
const intents: string[] = []

declare global { interface Window { backlogView: { gateway: typeof gateway; GatewayError: typeof GatewayError; opened: typeof opened; intents: typeof intents } } }
window.backlogView = { gateway, GatewayError, opened, intents }

if (params.has("unavailable")) gateway.failNext("read", new GatewayError("rejected", "The backlog is unavailable."))

function View() {
  const catalog = useBacklogCatalog(gateway)
  const [place, setPlace] = useState<BacklogLocation>()
  const first = catalog.data?.workspaces[0]?.id
  const at = place ?? { workspaceId: params.get("workspace") ?? first }
  return <Backlog gateway={gateway} catalog={catalog} location={at} navigation={{
    openBacklog: to => { intents.push("open " + to.backlogId); if (!params.has("stay")) setPlace(to) },
    openCreatedBacklog: to => { intents.push("created " + to.backlogId); setPlace(to) },
  }} />
}

createRoot(document.getElementById("root")!).render(<ThemeProvider><HostCapabilitiesProvider value={host}><View /></HostCapabilitiesProvider></ThemeProvider>)
