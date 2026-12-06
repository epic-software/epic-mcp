import type { default as mermaid, MermaidConfig } from "mermaid"
import type { Theme } from "./theme.ts"

export type DiagramRenderer = Pick<typeof mermaid, "initialize" | "render">
export type DiagramAppearance = Pick<MermaidConfig, "theme" | "look" | "themeVariables" | "themeCSS" | "flowchart">

export type ResourceReader = {
  readServerResource(request: { uri: string }): Promise<{
    contents: { uri: string; mimeType?: string; text?: string }[]
  }>
}

export function createDiagramRendererLoader(app: ResourceReader, uri: string) {
  let pending: Promise<DiagramRenderer> | undefined

  async function load() {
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
type Appearance = (theme: Theme) => DiagramAppearance
type SharedMermaid = { load: () => Promise<DiagramRenderer>; pending: Promise<void>; configured?: { theme: Theme; appearance?: Appearance } }

// One Mermaid instance per bridge, so a second view or a workspace switch does not read and evaluate it again.
const sharedMermaid = new WeakMap<ResourceReader, SharedMermaid>()

export function createMermaidRenderer(app: ResourceReader, appearance?: Appearance) {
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
      staging.style.cssText = "position:fixed;visibility:hidden;pointer-events:none"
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

function setSize(root: SVGSVGElement, width: number, height: number) {
  root.style.width = `${width}px`
  root.setAttribute("width", String(width))
  root.setAttribute("height", String(height))
  root.style.aspectRatio = `${width} / ${height}`
}

export function sizeMermaidSvg(root: SVGSVGElement) {
  root.style.display = "block"
  root.style.maxWidth = "100%"
  root.style.height = "auto"
  root.style.setProperty("background", "transparent", "important")
  const { width, height } = root.viewBox.baseVal
  if (width > 0 && height > 0) setSize(root, width, height)
}

export function fitMermaidSvg(root: SVGSVGElement): (() => void) | undefined {
  sizeMermaidSvg(root)

  function fitDrawing() {
    const screenToSvg = root.getScreenCTM()?.inverse()
    if (!screenToSvg) return false

    let left = Infinity
    let top = Infinity
    let right = -Infinity
    let bottom = -Infinity
    for (const child of root.children) {
      if (!(child instanceof SVGGraphicsElement) || child instanceof SVGDefsElement) continue
      const box = child.getBoundingClientRect()
      if (box.width === 0 && box.height === 0) continue
      const start = new DOMPoint(box.left, box.top).matrixTransform(screenToSvg)
      const end = new DOMPoint(box.right, box.bottom).matrixTransform(screenToSvg)
      left = Math.min(left, start.x, end.x)
      top = Math.min(top, start.y, end.y)
      right = Math.max(right, start.x, end.x)
      bottom = Math.max(bottom, start.y, end.y)
    }
    if (!Number.isFinite(left + top + right + bottom) || right <= left || bottom <= top) return false

    // The staging viewBox can be offset in the host. Fit the attached drawing and leave room for strokes and arrowheads.
    const inset = 6
    const width = right - left + 2 * inset
    const height = bottom - top + 2 * inset
    root.setAttribute("viewBox", `${left - inset} ${top - inset} ${width} ${height}`)
    setSize(root, width, height)
    return true
  }

  if (fitDrawing()) return

  // A force-mounted tab can still be hidden when its diagram is loaded.
  const observer = new ResizeObserver(() => {
    if (fitDrawing()) observer.disconnect()
  })
  observer.observe(root)
  return () => observer.disconnect()
}
