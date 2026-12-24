import { useEffect, useState } from "react"
import { createRoot } from "react-dom/client"
import { GatewayError } from "@epic/web-features/errors"
import { HostCapabilitiesProvider, type HostCapabilities } from "@epic/web-features/host"
import { KnowledgeIndexes, type IndexLocation } from "@epic/web-features/knowledge-index"
import { createIndexMemory } from "@epic/web-features/knowledge-index/memory"
import { ThemeProvider } from "@epic/web-ui/components/theme-provider"
import { createScope } from "@epic/web-ui/scope"
import "../../src/index.css"

// The shared view on the in-memory gateway: no widget shell, no host, no local copy and no bridge.
const params = new URLSearchParams(location.search)
const reading = params.has("reading")
const gateway = createIndexMemory(reading ? { creates: false, uploads: false, dossierEditing: false, summaries: false }
  : { idempotentWrites: true, maximumUploadBytes: params.has("small") ? 2048 : undefined })
const { document } = gateway
gateway.document = async (...args) => {
  const text = await document(...args)
  return params.has("rich") ? { markdown: text.markdown + "\nRead [the manual](https://example.com/manual).\n\n```mermaid\nflowchart LR\n  Pump --> Meter\n```\n" } : text
}
if (params.has("empty")) {
  const { catalog } = gateway
  gateway.catalog = async options => ({ ...await catalog(options), indexes: [] })
}
const { workspaces: [workspace] } = await gateway.catalog()

const host: HostCapabilities = {
  readOnly: params.has("readOnly"),
  writes: params.has("writes") ? { index: JSON.parse(params.get("writes")!) as NonNullable<HostCapabilities["writes"]>["index"] } : undefined,
  unavailable: params.has("unavailable") ? { index: { localCopies: "Copies are kept on a PC.", summaries: "Summaries are made on a PC." } } : undefined,
}
const intents: IndexLocation[] = []
const scope = createScope()

declare global { interface Window { indexView: { gateway: typeof gateway; GatewayError: typeof GatewayError; intents: typeof intents } } }
window.indexView = { gateway, GatewayError, intents }

function View() {
  const [place, setPlace] = useState<IndexLocation>(() => params.has("place") ? JSON.parse(params.get("place")!) as IndexLocation : { view: "home" })
  // The navigation is a new object in every render, as a shell without a memo passes it.
  return <KnowledgeIndexes gateway={gateway} location={place} workspace={{ requestedWorkspaceId: workspace.id }} workspaceScope={scope}
    emptyGuidance="Ask an editor to add one." navigation={{ open: to => { intents.push(to); if (!params.has("stay")) setPlace(to) } }} />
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
