import { useEffect, useState } from "react"
import { createRoot } from "react-dom/client"
import { Designer, type DesignerLocation } from "@epic/web-features/designer"
import { createDesignerMemory } from "@epic/web-features/designer/memory"
import { GatewayError } from "@epic/web-features/errors"
import { HostCapabilitiesProvider, type HostCapabilities } from "@epic/web-features/host"
import { Drafts } from "@epic/web-ui/chrome/leave-guard"
import { ThemeProvider } from "@epic/web-ui/components/theme-provider"
import { createMermaidRenderer } from "@epic/web-ui/diagram-renderer"
import { createScope } from "@epic/web-ui/scope"
import { useAskedHistory } from "./asked-history.tsx"
import "../../src/index.css"

// The shared view on the in-memory gateway: no widget shell, no host and no bridge.
const params = new URLSearchParams(location.search)
const without = params.getAll("without")
const gateway = createDesignerMemory({ idempotentWrites: params.has("idempotent"),
  implementation: !without.includes("implementation"), workItems: !without.includes("workItems"),
  providers: !without.includes("providers"), recorded: params.has("recorded"), withheld: params.has("withheld") })
if (params.has("more")) {
  const { trace } = gateway
  gateway.trace = async (...args) => ({ ...await trace(...args), moreEvidence: true, moreWorkItems: true })
}
const missing = params.get("missing")?.split(",")
if (missing) {
  const { trace } = gateway
  gateway.trace = async (...args) => ({ ...await trace(...args), evidenceUnavailable: missing.includes("evidence"),
    ...missing.includes("workItems") && { requirementWorkItems: {}, workItemsUnavailable: true } })
}
const { workspaces: [workspace] } = await gateway.workspaces!()
const { domains: [domain] } = await gateway.domains({ workspaceId: workspace.id })
if (params.has("empty")) gateway.domains = async () => ({ domains: [] })
if (params.has("contexts")) gateway.domains = async () => ({ domains: [domain, { ...domain, id: "Billing & tax/1", name: "Billing" }] })

/** Stands in for the copy of Mermaid that another shell brings. */
const drawing = { loadDiagramRenderer: async () => ({
  initialize() {},
  render: async () => ({ svg: '<svg xmlns="http://www.w3.org/2000/svg" viewBox="0 0 100 40"><text x="5" y="20">Drawn</text></svg>', diagramType: "flowchart" }),
}) }
const host: HostCapabilities = {
  readOnly: params.has("readOnly"),
  writes: params.has("writes") ? { designer: JSON.parse(params.get("writes")!) as NonNullable<HostCapabilities["writes"]>["designer"] } : undefined,
  unavailable: params.has("unavailable") ? { designer: { implementation: "Evidence is recorded on a PC.", workItems: "Work items are kept on a PC." } } : undefined,
  origin: params.has("origin") ? { designer: { implementation: "Evidence as the sender reported it.", workItems: "Work items as the sender reported them." } } : undefined,
  diagrams: params.has("diagrams") ? appearance => createMermaidRenderer(drawing, appearance) : undefined,
}
const intents: string[] = []
const scope = createScope()

declare global { interface Window { designerView: { gateway: typeof gateway; GatewayError: typeof GatewayError; intents: typeof intents } } }
window.designerView = { gateway, GatewayError, intents }

/** The location that the address names, as a shell with a router reads it. The IDs are free text, so they are query values. */
function address(): DesignerLocation {
  const query = new URLSearchParams(window.location.search)
  return { workspaceId: workspace.id, domainId: query.get("context") ?? undefined, scenarioId: query.get("scenario") ?? undefined }
}

function write(query: URLSearchParams, to: DesignerLocation) {
  for (const [name, value] of Object.entries({ context: to.domainId, scenario: to.scenarioId }))
    if (value) query.set(name, value)
    else query.delete(name)
}

function View() {
  const { place, go, drafts, revision, question } = useAskedHistory(scope, address, write)
  return <><Drafts.Provider value={drafts}><Designer key={revision} gateway={gateway} location={place} workspaceScope={scope} emptyGuidance="Ask a designer to add one." navigation={{
    openDomain: to => { intents.push("context " + to.domainId); if (!params.has("stay")) go(to) },
    openScenario: to => { intents.push("open " + to.scenarioId); if (!params.has("stay")) go(to) },
    showScenario: to => { intents.push("show " + to.scenarioId); go(to, true) },
  }} /></Drafts.Provider>{question}</>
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
