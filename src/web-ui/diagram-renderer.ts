import type { default as mermaid, MermaidConfig } from "mermaid"
import type { Theme } from "./theme.ts"

export type DiagramRenderer = Pick<typeof mermaid, "initialize" | "render">
export type DiagramAppearance = Pick<MermaidConfig, "theme" | "look" | "themeVariables" | "themeCSS" | "flowchart">

export type ResourceReader = {
  readServerResource(request: { uri: string }): Promise<{
    contents: { uri: string; mimeType?: string; text?: string }[]
  }>
}

/** A shell without a server resource to read brings its own copy of Mermaid. */
export type DiagramSource = ResourceReader | { loadDiagramRenderer(): Promise<DiagramRenderer> }

function createDiagramRendererLoader(source: DiagramSource, uri: string) {
  let pending: Promise<DiagramRenderer> | undefined
  const load = () => "loadDiagramRenderer" in source ? source.loadDiagramRenderer() : readRenderer(source)

  async function readRenderer(app: ResourceReader) {
    const result = await app.readServerResource({ uri })
    const resource = result.contents.find((item) => item.uri === uri && item.mimeType === "text/javascript")
    if (typeof resource?.text !== "string") throw new Error("Epic returned no diagram renderer.")

    // Load the pinned Epic resource through the app bridge and the host's existing CSP.
    const script = document.createElement("script")
    const nonce = document.querySelector<HTMLScriptElement>("script[nonce]")?.nonce
    if (nonce) script.nonce = nonce
    script.textContent = resource.text
    const target = globalThis as typeof globalThis & { mermaid?: DiagramRenderer }
    document.head.append(script)
    script.remove()
    const renderer = target.mermaid
    delete target.mermaid
    if (!renderer?.render || !renderer.initialize) throw new Error("The host could not load the diagram renderer.")
    return renderer
  }

  return () => pending ??= load().catch((error: unknown) => {
    pending = undefined
    throw error
  })
}

let nextDiagramId = 0

// Every Epic view renders diagrams with the Mermaid build the Workspace module serves.
const epicDiagramRendererUri = "epic://workspace/mermaid.js"
export type Appearance = (theme: Theme) => DiagramAppearance
/** Draws Mermaid source as SVG text. Without a result the caller left. */
export type RenderDiagram = (source: string, theme: Theme, signal: AbortSignal) => Promise<string | undefined>
type SharedMermaid = { load: () => Promise<DiagramRenderer>; pending: Promise<void>; configured?: { theme: Theme; appearance?: Appearance } }

// One Mermaid instance per source, so a second view or a workspace switch does not read and evaluate it again.
const sharedMermaid = new WeakMap<DiagramSource, SharedMermaid>()

/** Draws with the Mermaid of this source. Keep one source object for the life of the page: each one loads Mermaid once. */
export function createMermaidRenderer(app: DiagramSource, appearance?: Appearance): RenderDiagram {
  const mermaid = sharedMermaid.get(app) ?? { load: createDiagramRendererLoader(app, epicDiagramRendererUri), pending: Promise.resolve() }
  sharedMermaid.set(app, mermaid)

  return (source: string, theme: Theme, signal: AbortSignal) => {
    // Mermaid uses shared configuration. Finish a render before another theme or appearance configures it.
    const next = mermaid.pending.then(async () => {
      if (signal.aborted) return
      const renderer = await mermaid.load()
      if (signal.aborted) return
      if (mermaid.configured?.theme !== theme || mermaid.configured.appearance !== appearance) {
        renderer.initialize({
          startOnLoad: false, securityLevel: "strict", htmlLabels: false, suppressErrorRendering: true,
          theme: theme === "dark" ? "dark" : "neutral",
          ...appearance?.(theme),
          secure: ["secure", "securityLevel", "startOnLoad", "maxTextSize", "maxEdges", "suppressErrorRendering",
            "htmlLabels", "dompurifyConfig", "themeCSS"],
        })
        mermaid.configured = { theme, appearance }
      }

      const staging = document.createElement("div")
      // Mermaid looks up the staging SVG by document ID. The preview measures it again after isolation.
      staging.dataset.mermaidStaging = ""
      staging.style.cssText = "position:fixed;inset:0 auto auto 0;visibility:hidden;pointer-events:none"
      document.body.append(staging)
      try {
        const { svg } = await renderer.render(`epic-diagram-${++nextDiagramId}`, source, staging)
        return svg
      } finally {
        staging.remove()
      }
    })
    mermaid.pending = next.then(() => undefined, () => undefined)
    return next
  }
}

export function parseMermaidSvg(svg: string, label: string): SVGSVGElement {
  // Strict Mermaid rendering sanitizes the source. Removing links keeps the preview local.
  const template = document.createElement("template")
  template.innerHTML = svg
  const root = template.content.firstElementChild
  if (!(root instanceof SVGSVGElement)) throw new Error("Mermaid did not return an SVG.")
  for (const link of root.querySelectorAll("a")) link.replaceWith(...link.childNodes)
  if (!root.hasAttribute("aria-labelledby")) root.setAttribute("aria-label", label)
  return root
}
