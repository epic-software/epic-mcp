import { createContext, useContext, useEffect, useRef } from "react"
import { Markdown } from "@epic/web-ui/components/markdown"
import { useTheme } from "@epic/web-ui/components/theme-provider"
import { createMermaidRenderer, parseMermaidSvg, sizeMermaidSvg } from "@epic/web-ui/diagram-renderer"
import type { Theme } from "@epic/web-ui/theme"
import type { App } from "@modelcontextprotocol/ext-apps"
import { cleanMarkdown } from "./markdown-upload"

const diagramRendererUri = "epic://index/mermaid.js"
type RenderDiagram = ReturnType<typeof createIndexDiagramRenderer>

export const IndexDiagramRenderer = createContext<RenderDiagram | undefined>(undefined)
export const IndexLinkOpener = createContext<((url: string) => Promise<void>) | undefined>(undefined)

export function createIndexDiagramRenderer(app: Pick<App, "readServerResource">) {
  return createMermaidRenderer(app, diagramRendererUri)
}

async function showDiagram(code: HTMLElement, render: RenderDiagram, theme: Theme, signal: AbortSignal) {
  const source = code.parentElement
  if (!source || !code.textContent?.trim()) return

  try {
    const svg = await render(code.textContent, theme, signal)
    if (signal.aborted || !source.isConnected) return

    const root = parseMermaidSvg(svg ?? "", "Mermaid diagram")
    root.style.marginInline = "auto"

    const figure = document.createElement("figure")
    figure.className = "index-mermaid"
    const preview = document.createElement("div")
    preview.attachShadow({ mode: "open" }).append(root)
    const details = document.createElement("details")
    const summary = document.createElement("summary")
    summary.textContent = "Diagram source"
    details.append(summary)
    figure.append(preview, details)
    source.replaceWith(figure)
    details.append(source)
    sizeMermaidSvg(root)
    signal.addEventListener("abort", () => figure.replaceWith(source), { once: true })
  } catch {
    if (signal.aborted) return
    const message = document.createElement("p")
    message.className = "index-mermaid-message"
    message.textContent = "Mermaid preview unavailable. Diagram source is shown below."
    source.before(message)
    signal.addEventListener("abort", () => message.remove(), { once: true })
  }
}

export function UploadedMarkdown({ markdown, emptyMessage }: { markdown: string; emptyMessage: string }) {
  return <IndexMarkdown markdown={cleanMarkdown(markdown)} emptyMessage={emptyMessage} />
}

export function IndexMarkdown(props: { markdown: string; emptyMessage: string }) {
  const container = useRef<HTMLDivElement>(null)
  const render = useContext(IndexDiagramRenderer)
  const openLink = useContext(IndexLinkOpener)
  const { theme } = useTheme()

  // biome-ignore lint/correctness/useExhaustiveDependencies(props.markdown): New Markdown replaces the diagram source nodes.
  useEffect(() => {
    if (!render) return
    const abort = new AbortController()
    const diagrams = container.current?.querySelectorAll<HTMLElement>("pre > code.language-mermaid")
    for (const code of diagrams ?? []) void showDiagram(code, render, theme, abort.signal)
    return () => abort.abort()
  }, [render, theme, props.markdown])

  // The Index app has no hash router, so "#" links keep their native "back to top" behaviour.
  return <div ref={container} className="min-w-0 space-y-2">
    <Markdown {...props} openLink={openLink} allowFragmentLinks />
  </div>
}
