import { createContext, useContext, useEffect, useRef, useState, type ComponentProps, type MouseEvent } from "react"
import { Markdown } from "@epic/web-ui/components/markdown"
import { ExternalLinkFallback } from "@epic/web-ui/components/external-link-fallback"
import { useTheme } from "@epic/web-ui/components/theme-provider"
import { createDiagramRendererLoader } from "@epic/web-ui/diagram-renderer"
import type { Theme } from "@epic/web-ui/theme"
import type { App } from "@modelcontextprotocol/ext-apps"
import { externalMarkdownUrl } from "./markdown-links"

const diagramRendererUri = "epic://index/mermaid.js"
type RenderDiagram = ReturnType<typeof createIndexDiagramRenderer>

export const IndexDiagramRenderer = createContext<RenderDiagram | undefined>(undefined)
export const IndexLinkOpener = createContext<((url: string) => Promise<void>) | undefined>(undefined)

let nextDiagramId = 0

export function createIndexDiagramRenderer(app: Pick<App, "readServerResource">) {
  const load = createDiagramRendererLoader(app, diagramRendererUri)
  let configuredTheme: Theme | undefined
  let pending = Promise.resolve()

  return (source: string, theme: Theme, signal: AbortSignal) => {
    // Mermaid uses shared configuration. Finish a render before switching themes.
    const next = pending.then(async () => {
      if (signal.aborted) return
      const renderer = await load()
      if (signal.aborted) return
      if (configuredTheme !== theme) {
        renderer.initialize({
          startOnLoad: false, securityLevel: "strict", htmlLabels: false, suppressErrorRendering: true,
          theme: theme === "dark" ? "dark" : "neutral",
          secure: ["secure", "securityLevel", "startOnLoad", "maxTextSize", "maxEdges", "suppressErrorRendering",
            "htmlLabels", "dompurifyConfig", "themeCSS"],
        })
        configuredTheme = theme
      }

      const staging = document.createElement("div")
      staging.style.cssText = "position:fixed;visibility:hidden;pointer-events:none"
      document.body.append(staging)
      try {
        const { svg } = await renderer.render(`index-diagram-${++nextDiagramId}`, source, staging)
        return svg
      } finally {
        staging.remove()
      }
    })
    pending = next.then(() => undefined, () => undefined)
    return next
  }
}

async function showDiagram(code: HTMLElement, render: RenderDiagram, theme: Theme, signal: AbortSignal) {
  const source = code.parentElement
  if (!source || !code.textContent?.trim()) return

  try {
    const svg = await render(code.textContent, theme, signal)
    if (signal.aborted || !source.isConnected) return

    // Strict mode sanitizes Mermaid output. Keep its generated CSS inside this diagram.
    const template = document.createElement("template")
    template.innerHTML = svg ?? ""
    const root = template.content.firstElementChild
    if (!(root instanceof SVGSVGElement)) throw new Error("Mermaid did not return an SVG.")
    for (const link of root.querySelectorAll("a")) link.replaceWith(...link.childNodes)
    if (!root.hasAttribute("aria-labelledby")) root.setAttribute("aria-label", "Mermaid diagram")
    const width = root.viewBox.baseVal.width
    root.style.display = "block"
    root.style.marginInline = "auto"
    root.style.width = "100%"
    root.style.maxWidth = width > 0 ? `min(100%, ${width}px)` : "100%"
    root.style.height = "auto"
    root.style.setProperty("background", "transparent", "important")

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

export function IndexMarkdown(props: ComponentProps<typeof Markdown>) {
  const container = useRef<HTMLDivElement>(null)
  const render = useContext(IndexDiagramRenderer)
  const openLink = useContext(IndexLinkOpener)
  const [blockedUrl, setBlockedUrl] = useState<string>()
  const [linkError, setLinkError] = useState<string>()
  const { theme } = useTheme()

  useEffect(() => {
    setBlockedUrl(undefined)
    setLinkError(undefined)
  }, [props.markdown])

  async function followLink(event: MouseEvent<HTMLDivElement>) {
    if (event.defaultPrevented || event.button > 1 || !(event.target instanceof Element)) return
    const anchor = event.target.closest("a[href]")
    const href = anchor?.getAttribute("href")?.trim()
    if (!href || href.startsWith("#")) return
    event.preventDefault()
    setBlockedUrl(undefined)
    setLinkError(undefined)
    let url: string | null
    try { url = externalMarkdownUrl(href) }
    catch { setLinkError("Only HTTP and HTTPS links can be opened."); return }
    if (!url) return
    try {
      if (!openLink) throw new Error("Host link opening is unavailable.")
      await openLink(url)
    } catch { setBlockedUrl(url) }
  }

  useEffect(() => {
    if (!render) return
    const abort = new AbortController()
    const diagrams = container.current?.querySelectorAll<HTMLElement>("pre > code.language-mermaid")
    for (const code of diagrams ?? []) void showDiagram(code, render, theme, abort.signal)
    return () => abort.abort()
  }, [render, theme, props.markdown])

  return <div className="min-w-0 space-y-2">
    <div ref={container} onClick={followLink} onAuxClick={followLink}><Markdown {...props} /></div>
    {linkError && <p role="alert" className="text-xs text-destructive">{linkError}</p>}
    {blockedUrl && <ExternalLinkFallback url={blockedUrl} />}
  </div>
}
