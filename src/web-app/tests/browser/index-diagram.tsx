import { useState } from "react"
import { createMermaidRenderer } from "@epic/web-ui/diagram-renderer"
import { HostCapabilitiesProvider, type HostCapabilities } from "@epic/web-features/host"
import { IndexMarkdown } from "../../../web-features/knowledge-index/index-markdown.tsx"

const resources: Parameters<typeof createMermaidRenderer>[0] = {
  async readServerResource({ uri }) {
    const { default: text } = await import("../../dist-mcp/mermaid.js?raw")
    return { contents: [{ uri, mimeType: "text/javascript", text }] }
  },
}

const specimens: Record<string, string> = {
  padded: '<rect width="100" height="100" fill="none" stroke="black" stroke-width="15"/>',
  line: '<defs><marker id="arrow" markerUnits="userSpaceOnUse" markerWidth="24" markerHeight="24" refY="12"><path d="M0 0 24 12 0 24Z"/></marker></defs><g><line x1="20" y1="80" x2="150" y2="80" stroke="black" stroke-width="8" marker-end="url(#arrow)" style="filter:drop-shadow(0px 30px 0px black)"/></g>',
  strokeMarker: '<defs><marker id="arrow" markerUnits="strokeWidth" markerWidth="6" markerHeight="6" refY="3"><path d="M0 0 6 3 0 6Z"/></marker></defs><line x1="20" y1="80" x2="150" y2="80" stroke="black" stroke-width="8" marker-end="url(#arrow)"/>',
  text: '<g><text x="12" y="30" font-size="12">Label</text></g>',
}

const charts: Record<string, string[]> = {
  class: ["classDiagram", "Order *-- Line", "Order o-- Customer"],
  sankey: ["sankey-beta", "A,B,9", "A,C,1", "B,D,9", "C,D,1"],
  gantt: ["gantt", "dateFormat YYYY-MM-DD", "section Plan", "Phase 1 :2025-03-01, 30d", "Phase 2 :2025-04-01, 30d"],
  userMarker: ["flowchart LR", "A ==> B"],
  percentage: ["flowchart LR", "A[Percentage width] --> B[End]", "style A width:100%"],
  flow: [
    "flowchart LR",
    "  A[Start with the complete request] --> B[Load the required details] --> C[Calculate the approved result] --> D[Finish with the signed record]",
    "  style A stroke:#f00,stroke-width:40px",
    "  style D stroke:#f00,stroke-width:40px",
  ],
}

export function IndexDiagram() {
  const params = new URLSearchParams(location.search)
  const shape = params.get("shape") ?? "flow"
  const [mounted, setMounted] = useState(true)
  const fixture = Object.hasOwn(specimens, shape) ? specimens[shape] : undefined
  const chart = Object.hasOwn(charts, shape) ? charts[shape] : charts.flow
  const markdown = ["```mermaid", ...chart, "```"].join("\n")
  const [host] = useState<HostCapabilities>(() => {
    let attempts = 0
    return { diagrams(appearance) {
      const renderMermaid = createMermaidRenderer(resources, appearance)
      return async (source, theme, signal) => {
        if (params.has("failOnce") && ++attempts === 1) throw new Error("Initial diagram render failed.")
        if (fixture) {
          const box = shape === "padded" ? "-20 -20 140 140" : "0 0 100 100"
          return '<svg xmlns="http://www.w3.org/2000/svg" viewBox="' + box + '">' + fixture + "</svg>"
        }
        const svg = await renderMermaid(source, theme, signal)
        if (svg) document.body.dataset.stagingViewBox = new DOMParser().parseFromString(svg, "image/svg+xml").documentElement.getAttribute("viewBox") ?? ""
        return svg
      }
    } }
  })
  return <HostCapabilitiesProvider value={host}>
    {params.has("unmount") && <button type="button" onClick={() => setMounted(false)}>Unmount diagram</button>}
    {mounted && <IndexMarkdown markdown={markdown} emptyMessage="" />}
  </HostCapabilitiesProvider>
}
