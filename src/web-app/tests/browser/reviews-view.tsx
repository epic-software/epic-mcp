import { createRoot } from "react-dom/client"
import { GatewayError } from "@epic/web-features/errors"
import { HostCapabilitiesProvider, type HostCapabilities } from "@epic/web-features/host"
import { WorkspaceFindings } from "@epic/web-features/reviews"
import type { FindingLocation } from "@epic/web-features/reviews"
import { reviewFixtures } from "@epic/web-features/reviews/fixtures"
import type { FindingRecord } from "@epic/web-features/reviews/gateway"
import { createReviewMemory } from "@epic/web-features/reviews/memory"
import { reviewParsers } from "@epic/web-features/reviews/payloads"
import { ThemeProvider } from "@epic/web-ui/components/theme-provider"
import { createScope } from "@epic/web-ui/scope"
import { useAskedHistory } from "./asked-history.tsx"
import "../../src/index.css"
import "@epic/web-features/reviews/reviews-styles.css"

// The shared view on the in-memory gateway: no widget shell, no host and no bridge.
const params = new URLSearchParams(location.search)
const elsewhere = params.has("elsewhere")
const gateway = createReviewMemory({ excerpt: !elsewhere, pageSize: 2 })
const { finding, findings } = gateway

/** What a server that keeps the owner and the repository to itself answers. */
function kept({ finding: { owner: _owner, repository: _repository, ...rest }, ...record }: FindingRecord): FindingRecord {
  return { ...record, finding: { ...rest, repositoryName: params.get("repository") } }
}
if (elsewhere) gateway.finding = async (...args) => kept(await finding(...args))
if (params.has("text")) {
  const title = "<img src=x onerror=alert(1)> **bold** [link](https://example.com)"
  gateway.findings = async (...args) => {
    const page = await findings(...args)
    return { ...page, items: page.items.map(item => ({ ...item, title })) }
  }
  gateway.finding = async (...args) => {
    const record = await finding(...args)
    return { ...record, finding: { ...record.finding, title, impact: "# Impact\n<b>none</b>" } }
  }
}
if (params.has("refused")) gateway.findings = async () => { throw new GatewayError("rejected", "The server refused the list.") }
const host: HostCapabilities = elsewhere ? {
  origin: { reviews: { findings: "Checked on the PC of the author and approved by a person. The code was not read here." } },
  unavailable: { reviews: { excerpt: "Open Epic on a PC with the checkout to see the code." } },
} : params.has("absent") ? { unavailable: { reviews: { findings: "Findings are kept elsewhere." } } } : {}

declare global { interface Window { reviewsView: { gateway: typeof gateway; GatewayError: typeof GatewayError; release?(): void } } }
window.reviewsView = { gateway, GatewayError }

const { finding: { workspaceId } } = reviewParsers.finding(structuredClone(reviewFixtures.finding), "")
const shell = createScope()
const workspace = { id: params.has("empty") ? "other" : workspaceId, name: "Orders" }

function readAddress(): FindingLocation | undefined {
  const [scanId, findingId] = new URLSearchParams(location.search).get("finding")?.split("/") ?? []
  return scanId && findingId ? { scanId, findingId } : undefined
}
function writeAddress(query: URLSearchParams, to?: FindingLocation) {
  if (to) query.set("finding", to.scanId + "/" + to.findingId)
  else query.delete("finding")
}

/** A shell with addresses: the open finding is in the address, and Back and Forward move it. */
function Addressed() {
  const { place, go } = useAskedHistory(shell, readAddress, writeAddress)
  return <WorkspaceFindings gateway={gateway} workspace={workspace} finding={place} openFinding={to => go(to)} />
}

createRoot(window.document.getElementById("root")!).render(<ThemeProvider><HostCapabilitiesProvider value={host}>
  {params.has("addressed") ? <Addressed /> : <WorkspaceFindings gateway={gateway} workspace={workspace} />}
</HostCapabilitiesProvider></ThemeProvider>)
