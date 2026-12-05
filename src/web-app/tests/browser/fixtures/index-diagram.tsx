import { IndexDiagramRenderer, IndexMarkdown } from "../../../src/features/index/index-markdown.tsx"

// The renderer has accounted for a thick stroke outside the drawing's unstroked bounds.
const thickOutline = '<svg xmlns="http://www.w3.org/2000/svg" viewBox="-20 -20 140 140"><g><rect width="100" height="100" fill="none" stroke="black" stroke-width="15"/></g></svg>'
const renderThickOutline = async () => thickOutline

export function IndexDiagram() {
  const markdown = ["```mermaid", "flowchart TD; A[Outline]", "```"].join("\n")
  return <IndexDiagramRenderer.Provider value={renderThickOutline}>
    <IndexMarkdown markdown={markdown} emptyMessage="" />
  </IndexDiagramRenderer.Provider>
}
