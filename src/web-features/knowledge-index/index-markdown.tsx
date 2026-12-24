import { useEffect, useMemo, useState } from "react"
import { Button } from "@epic/web-ui/components/button"
import { Markdown } from "@epic/web-ui/components/markdown"
import { useMermaidPreview } from "@epic/web-ui/components/mermaid-preview"
import { useTheme } from "@epic/web-ui/components/theme-provider"
import type { Appearance } from "@epic/web-ui/diagram-renderer"
import { useHostCapabilities } from "../host.tsx"
import { cleanMarkdown } from "./markdown-upload.tsx"

/** A document is drawn in the plain themes of Mermaid, because its author chose the diagram and not this view. */
const plainAppearance: Appearance = theme => ({ theme: theme === "dark" ? "dark" : "neutral" })

function IndexMermaidDiagram({ source }: { source: string }) {
  const { diagrams } = useHostCapabilities()
  const render = useMemo(() => diagrams?.(plainAppearance), [diagrams])
  const { theme } = useTheme()
  const { preview, status, overflows } = useMermaidPreview(render, source, theme, "Mermaid diagram")
  const [sourceOpen, setSourceOpen] = useState(false)
  const [fullSize, setFullSize] = useState(false)

  useEffect(() => {
    if (status === "error") setSourceOpen(true)
  }, [status])

  return <figure className="index-mermaid min-w-0 space-y-2">
    {status === "error" && <p role="alert" className="text-sm text-muted-foreground">Mermaid preview unavailable.</p>}
    <div hidden={status === "error"}>
      {(status === "ready" && (overflows || fullSize)) && <Button type="button" className="mb-2" size="sm" variant={fullSize ? "secondary" : "outline"}
        aria-pressed={fullSize} onClick={() => setFullSize(value => !value)}>Full size</Button>}
      <section className={fullSize ? "max-h-[60dvh] overflow-auto rounded-md border focus-visible:ring-2 focus-visible:ring-ring" : undefined}
        aria-label={fullSize ? "Full-size Mermaid diagram" : "Mermaid diagram preview"} tabIndex={fullSize ? 0 : undefined}>
        <div ref={preview} data-center="" data-full-size={fullSize ? "" : undefined} />
      </section>
    </div>
    <details open={sourceOpen} onToggle={event => setSourceOpen(event.currentTarget.open)}>
      <summary className="cursor-pointer text-sm text-muted-foreground">Diagram source</summary>
      <pre className="epic-source-code"><code>{source}</code></pre>
    </details>
  </figure>
}

export function UploadedMarkdown({ markdown, emptyMessage }: { markdown: string; emptyMessage: string }) {
  return <IndexMarkdown markdown={cleanMarkdown(markdown)} emptyMessage={emptyMessage} />
}

export function IndexMarkdown(props: { markdown: string; emptyMessage: string }) {
  const { diagrams, openLink } = useHostCapabilities()
  return <div className="min-w-0 space-y-2">
    <Markdown {...props} openLink={openLink} MermaidDiagram={diagrams ? IndexMermaidDiagram : undefined} />
  </div>
}
