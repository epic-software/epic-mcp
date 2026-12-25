import { useEffect, useState } from "react"
import { createRoot } from "react-dom/client"
import { GatewayError } from "@epic/web-features/errors"
import { HostCapabilitiesProvider, type HostCapabilities } from "@epic/web-features/host"
import { KnowledgeIndexes, type IndexLocation } from "@epic/web-features/knowledge-index"
import { createIndexMemory } from "@epic/web-features/knowledge-index/memory"
import { Drafts } from "@epic/web-ui/chrome/leave-guard"
import { ThemeProvider } from "@epic/web-ui/components/theme-provider"
import { createScope } from "@epic/web-ui/scope"
import { useAskedHistory } from "./asked-history.tsx"
import "../../src/index.css"

// The shared view on the in-memory gateway: no widget shell, no host, no local copy and no bridge.
const params = new URLSearchParams(location.search)
const reading = params.has("reading")
const gateway = createIndexMemory(reading ? { creates: false, uploads: false, dossierEditing: false, summaries: false }
  : { idempotentWrites: true, summaries: !params.has("http"), maximumUploadBytes: params.has("small") ? 2048 : undefined })
const { document } = gateway
gateway.document = async (...args) => {
  const text = await document(...args)
  return params.has("rich") ? { markdown: text.markdown + "\nRead [the manual](https://example.com/manual).\n\n```mermaid\nflowchart LR\n  Pump --> Meter\n```\n" } : text
}
const { workspaces: [workspace] } = await gateway.catalog()
if (params.has("empty") || params.has("nowhere")) {
  const { catalog } = gateway
  gateway.catalog = async options => ({ ...await catalog(options), indexes: [], ...params.has("nowhere") && { workspaces: [] } })
}

const host: HostCapabilities = {
  readOnly: params.has("readOnly"),
  writes: params.has("writes") ? { index: JSON.parse(params.get("writes")!) as NonNullable<HostCapabilities["writes"]>["index"] } : undefined,
  unavailable: params.has("unavailable") ? { index: { localCopies: "Copies are kept on a PC.", summaries: "Summaries are made on a PC." } } : undefined,
}
const intents: IndexLocation[] = []
const scope = createScope()

declare global { interface Window { indexView: { gateway: typeof gateway; GatewayError: typeof GatewayError; intents: typeof intents } } }
window.indexView = { gateway, GatewayError, intents }

/** The location that the address names. */
function address(): IndexLocation {
  const named = new URLSearchParams(location.search).get("place")
  return named === null ? { view: "home" } : JSON.parse(named) as IndexLocation
}

function write(query: URLSearchParams, to: IndexLocation) {
  query.set("place", JSON.stringify(to))
}

function View() {
  const { place, go, drafts, revision, question } = useAskedHistory(scope, address, write)
  // The navigation is a new object in every render, as a shell without a memo passes it.
  return <><Drafts.Provider value={drafts}><KnowledgeIndexes key={revision} gateway={gateway} location={place} workspace={{ requestedWorkspaceId: workspace.id, ...params.has("http") && { preferredOwner: workspace.id, fixedOwner: true } }} workspaceScope={scope}
    emptyGuidance="Ask an editor to add one." navigation={{ open: to => { intents.push(to); if (!params.has("stay")) go(to) } }} />
  </Drafts.Provider>{question}</>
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

createRoot(window.document.getElementById("root")!).render(<ThemeProvider><Shell /></ThemeProvider>)
