import { useEffect, useRef, useState } from "react"
import { parseMermaidSvg, type createMermaidRenderer } from "../diagram-renderer.ts"
import { observeSvgDiagram } from "../svg-diagram-viewport.ts"
import type { Theme } from "../theme.ts"

const previewCss = [
  "svg { display: block; max-width: 100%; height: auto; background: transparent !important; }",
  ":host([data-center]) > svg { margin-inline: auto; }",
  ":host([data-full-size]) > svg { max-width: none; }",
].join("\n")

export function useMermaidPreview(render: ReturnType<typeof createMermaidRenderer> | undefined, source: string, theme: Theme, label: string) {
  const preview = useRef<HTMLDivElement>(null)
  const [status, setStatus] = useState<"loading" | "ready" | "error">("loading")

  const [overflows, setOverflows] = useState(false)

  useEffect(() => {
    const host = preview.current
    if (!host || !render) return
    const shadow = host.shadowRoot ?? host.attachShadow({ mode: "open" })
    const abort = new AbortController()
    setStatus(current => current === "error" ? "loading" : current)
    let stop: (() => void) | undefined
    const fail = () => {
      if (abort.signal.aborted) return
      shadow.replaceChildren()
      setStatus("error")
    }

    void render(source, theme, abort.signal).then(result => {
      if (abort.signal.aborted) return
      const svg = parseMermaidSvg(result ?? "", label)
      const style = document.createElement("style")
      style.textContent = previewCss
      svg.style.maxWidth = ""
      svg.style.opacity = "0"
      shadow.replaceChildren(style, svg)
      stop = observeSvgDiagram(svg, host, tooWide => {
        svg.style.removeProperty("opacity")
        setOverflows(tooWide)
        setStatus("ready")
      }, fail)
    }).catch(fail)

    return () => {
      abort.abort()
      stop?.()
    }
  }, [render, source, theme, label])

  return { preview, status, overflows }
}
