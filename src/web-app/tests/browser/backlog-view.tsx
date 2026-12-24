import { useEffect, useState } from "react"
import { createRoot } from "react-dom/client"
import { Backlog, useBacklogCatalog, type BacklogLocation } from "@epic/web-features/backlog"
import { isRecordKind } from "@epic/web-features/backlog/rows"
import { createBacklogMemory } from "@epic/web-features/backlog/memory"
import { GatewayError, type FailureKind } from "@epic/web-features/errors"
import { HostCapabilitiesProvider, type HostCapabilities } from "@epic/web-features/host"
import { ThemeProvider } from "@epic/web-ui/components/theme-provider"
import "../../src/index.css"

// The shared view on the in-memory gateway: no widget shell, no host and no bridge.
const params = new URLSearchParams(location.search)
const gateway = createBacklogMemory({ idempotentRequirementSave: params.has("idempotent") })
const opened: { slot: string; part: unknown }[] = []
const host: HostCapabilities = params.has("readOnly") ? { readOnly: true } : params.has("writes") ? {
  writes: { backlog: JSON.parse(params.get("writes")!) as NonNullable<HostCapabilities["writes"]>["backlog"] },
} : params.has("host") ? {
  reportOpen: (slot, part) => {
    opened.push({ slot, part })
    return () => { opened.push({ slot, part: null }) }
  },
} : {}
const intents: string[] = []

declare global { interface Window { backlogView: { gateway: typeof gateway; GatewayError: typeof GatewayError; opened: typeof opened; intents: typeof intents } } }
window.backlogView = { gateway, GatewayError, opened, intents }

if (params.has("empty")) {
  const read = gateway.read.bind(gateway)
  gateway.read = async (request, options) => {
    const view = await read(request, options)
    return { ...view, requirements: [], progress: [], readiness: [], plan: { ...view.plan, milestones: [], gates: [], items: [], tests: [], evidence: [], scenarios: [], decisions: [], baselines: [] } }
  }
}
if (params.has("unavailable")) {
  const kind = (params.get("unavailable") || "rejected") as FailureKind
  // Without a kind this is a server that is out of reach for a moment.
  const code = params.get("code") ?? (params.get("unavailable") ? undefined : "MOD101")
  gateway.failNext(params.has("catalog") ? "catalog" : "read", new GatewayError(kind, "The backlog is unavailable.", { code }))
}

/** The location that the address names, as a shell with a router reads it. */
function address(): BacklogLocation {
  const query = new URLSearchParams(window.location.search)
  const [kind, id] = [query.get("kind"), query.get("id")]
  return { workspaceId: query.get("workspace") ?? undefined, backlogId: query.get("plan") ?? undefined,
    record: isRecordKind(kind) && id ? { kind, id } : undefined }
}

function View() {
  const catalog = useBacklogCatalog(gateway)
  const [place, setPlace] = useState<BacklogLocation | undefined>(address)
  useEffect(() => {
    const follow = () => setPlace(address())
    window.addEventListener("popstate", follow)
    return () => window.removeEventListener("popstate", follow)
  }, [])
  function go(to: BacklogLocation) {
    const url = new URL(window.location.href)
    for (const [name, value] of Object.entries({ workspace: to.workspaceId, plan: to.backlogId, kind: to.record?.kind, id: to.record?.id }))
      if (value) url.searchParams.set(name, value)
      else url.searchParams.delete(name)
    window.history.pushState(null, "", url)
    setPlace(to)
  }
  const first = catalog.data?.workspaces[0]?.id
  const at = { ...place, workspaceId: place?.workspaceId ?? first }
  return <Backlog gateway={gateway} catalog={catalog} location={at} navigation={{
    openBacklog: to => { intents.push("open " + to.backlogId); if (!params.has("stay")) go(to) },
    openCreatedBacklog: to => { intents.push("created " + to.backlogId); go(to) },
    openRecord: to => { intents.push("record " + (to.record ? to.record.kind + " " + to.record.id : "none")); go(to) },
  }} />
}

/** A right can end while a person works, so the shell may change its mind. */
function Shell() {
  const [capabilities, setCapabilities] = useState(host)
  useEffect(() => {
    const change = (event: Event) => setCapabilities((event as CustomEvent<HostCapabilities>).detail)
    window.addEventListener("change-capabilities", change)
    return () => window.removeEventListener("change-capabilities", change)
  }, [])
  return <HostCapabilitiesProvider value={capabilities}><View /></HostCapabilitiesProvider>
}

createRoot(document.getElementById("root")!).render(<ThemeProvider><Shell /></ThemeProvider>)
