import { createMermaidRenderer } from "@epic/web-ui/diagram-renderer"
import { IndexDiagramRenderer, IndexMarkdown } from "../../src/features/index/index-markdown.tsx"

const renderMermaid = createMermaidRenderer({
  async readServerResource({ uri }) {
    const { default: text } = await import("../../dist-mcp/mermaid.js?raw")
    return { contents: [{ uri, mimeType: "text/javascript", text }] }
  },
})

const specimens = {
  padded: '<rect width="100" height="100" fill="none" stroke="black" stroke-width="15"/>',
  line: '<defs><marker id="arrow" markerUnits="userSpaceOnUse" markerWidth="24" markerHeight="24" refY="12"><path d="M0 0 24 12 0 24Z"/></marker></defs><g><line x1="20" y1="80" x2="150" y2="80" stroke="black" stroke-width="8" marker-end="url(#arrow)" style="filter:drop-shadow(0px 30px 0px black)"/></g>',
  text: '<g><text x="12" y="30" font-size="12">Label</text></g>',
}

export function IndexDiagram() {
  const shape = new URLSearchParams(location.search).get("shape")
  const specimen = shape === "line" || shape === "padded" || shape === "text" ? shape : undefined
  const flow = [
    "flowchart LR",
    "  A[Start with the complete request] --> B[Load the required details] --> C[Calculate the approved result] --> D[Finish with the signed record]",
    "  style A stroke:#f00,stroke-width:40px",
    "  style D stroke:#f00,stroke-width:40px",
  ].join("\n")
  const markdown = ["```mermaid", flow, "```"].join("\n")
  const render: typeof renderMermaid = async (source, theme, signal) => {
    if (specimen) {
      const box = specimen === "padded" ? "-20 -20 140 140" : "0 0 100 100"
      return '<svg xmlns="http://www.w3.org/2000/svg" viewBox="' + box + '">' + specimens[specimen] + "</svg>"
    }
    const svg = await renderMermaid(source, theme, signal)
    if (svg) document.body.dataset.stagingViewBox = new DOMParser().parseFromString(svg, "image/svg+xml").documentElement.getAttribute("viewBox") ?? ""
    return svg
  }
  return <IndexDiagramRenderer.Provider value={render}>
    <IndexMarkdown markdown={markdown} emptyMessage="" />
  </IndexDiagramRenderer.Provider>
}
