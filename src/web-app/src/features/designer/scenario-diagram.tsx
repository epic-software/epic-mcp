import { createContext, useContext, useMemo, type ReactNode } from "react"
import type { ResourceReader } from "@epic/web-ui/diagram-renderer"
import { createMermaidRenderer, type DiagramAppearance } from "@epic/web-ui/diagram-renderer"
import { useMermaidPreview } from "@epic/web-ui/components/mermaid-preview"
import { useTheme } from "@epic/web-ui/components/theme-provider"
import type { Theme } from "@epic/web-ui/theme"
import { Card, CardContent } from "@epic/web-ui/components/card"

function diagramAppearance(theme: Theme): DiagramAppearance {
  const dark = theme === "dark"
  return {
    theme: "base",
    look: "classic",
    // Mermaid cannot read custom properties. These are the values of the token named beside each one.
    themeVariables: {
      darkMode: dark,
      fontFamily: '"Segoe UI", Arial, sans-serif',
      fontSize: "16px",
      primaryColor: dark ? "#22364b" : "#e0eaf5", // --accent
      primaryTextColor: dark ? "#f2f5fa" : "#111827", // --foreground
      primaryBorderColor: dark ? "#6e7d8e" : "#8c99a9", // --input
      lineColor: dark ? "#a9b6c5" : "#58687c", // --muted-foreground
      edgeLabelBackground: dark ? "#101a26" : "#ffffff", // --card
    },
    themeCSS: ".node rect.label-container { rx: 6px; ry: 6px; }",
    flowchart: { curve: "rounded", padding: 6, nodeSpacing: 14, rankSpacing: 28, wrappingWidth: 121 },
  }
}

const ScenarioDiagramRenderer = createContext<ReturnType<typeof createMermaidRenderer> | undefined>(undefined)

export function ScenarioDiagramProvider({ app, children }: { app: ResourceReader; children: ReactNode }) {
  const render = useMemo(() => createMermaidRenderer(app, diagramAppearance), [app])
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
  const { preview, status } = useMermaidPreview(render, source, theme, "Process flow diagram")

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
