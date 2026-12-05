import { createContext, useContext, useEffect, useMemo, useRef, useState, type ReactNode } from "react"
import type { ResourceReader } from "@epic/web-ui/diagram-renderer"
import { createMermaidRenderer, fitMermaidSvg, parseMermaidSvg, type DiagramAppearance } from "@epic/web-ui/diagram-renderer"
import { useTheme } from "@epic/web-ui/components/theme-provider"
import type { Theme } from "@epic/web-ui/theme"
import { Card, CardContent } from "@epic/web-ui/components/card"

function diagramAppearance(theme: Theme): DiagramAppearance {
  const dark = theme === "dark"
  return {
    theme: "base",
    look: "classic",
    themeVariables: {
      darkMode: dark,
      fontFamily: '"Segoe UI", Arial, sans-serif',
      fontSize: "16px",
      primaryColor: dark ? "#203847" : "#f0f9ff",
      primaryTextColor: dark ? "#e3e7eb" : "#202a3b",
      primaryBorderColor: dark ? "#668096" : "#7185a0",
      lineColor: dark ? "#aeb7c5" : "#64748b",
      edgeLabelBackground: dark ? "#141619" : "#ffffff",
    },
    themeCSS: ".node rect.label-container { rx: 6px; ry: 6px; }",
    flowchart: { curve: "rounded", padding: 6, nodeSpacing: 14, rankSpacing: 28, wrappingWidth: 121 },
  }
}

const ScenarioDiagramRenderer = createContext<ReturnType<typeof createMermaidRenderer> | undefined>(undefined)

// A renderer loads its own copy of Mermaid. Sharing one keeps a scenario or tab change from loading it again.
export function ScenarioDiagramProvider({ app, children }: { app: ResourceReader; children: ReactNode }) {
  const render = useMemo(() => createMermaidRenderer(app, "epic://workspace/mermaid.js", diagramAppearance), [app])
  return <ScenarioDiagramRenderer.Provider value={render}>{children}</ScenarioDiagramRenderer.Provider>
}

function useScenarioDiagramRenderer() {
  const render = useContext(ScenarioDiagramRenderer)
  if (!render) throw new Error("A scenario diagram needs a ScenarioDiagramProvider.")
  return render
}

export function ScenarioDiagram({ source }: { source: string }) {
  const render = useScenarioDiagramRenderer()
  const { theme } = useTheme()
  const preview = useRef<HTMLDivElement>(null)
  const [status, setStatus] = useState<"loading" | "ready" | "error">("loading")

  useEffect(() => {
    const element = preview.current
    if (!element) return
    const shadow = element.shadowRoot ?? element.attachShadow({ mode: "open" })
    const abort = new AbortController()
    let stopFitting: (() => void) | undefined
    shadow.replaceChildren()
    setStatus("loading")

    void render(source, theme, abort.signal).then(svg => {
      if (abort.signal.aborted) return
      const root = parseMermaidSvg(svg ?? "", "Process flow diagram")
      shadow.replaceChildren(root)
      stopFitting = fitMermaidSvg(root)
      setStatus("ready")
    }).catch(() => {
      if (!abort.signal.aborted) setStatus("error")
    })
    return () => {
      abort.abort()
      stopFitting?.()
    }
  }, [render, source, theme])

  return <figure className="min-w-0 space-y-2">
    <Card className="w-full min-w-0 gap-0 py-0 shadow-none"
      role="region" aria-label="Process flow diagram" hidden={status === "error"}>
      {status === "loading" && <p role="status" className="p-2 text-sm text-muted-foreground">Rendering flow diagram…</p>}
      <CardContent ref={preview} className="min-w-0 p-2" />
    </Card>
    {status === "error"
      ? <div className="space-y-2">
        <p role="alert" className="text-sm text-destructive">The flow diagram could not render. Its source is shown below.</p>
        <pre className="max-h-64 overflow-auto rounded-lg border bg-muted p-3 text-sm"><code>{source}</code></pre>
      </div>
      : <details className="text-sm text-muted-foreground">
        <summary className="cursor-pointer font-medium">Diagram source</summary>
        <pre className="mt-2 max-h-64 overflow-auto rounded-lg border bg-muted p-3"><code>{source}</code></pre>
      </details>}
  </figure>
}
