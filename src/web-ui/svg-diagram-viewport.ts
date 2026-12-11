import { diagramViewBox, measureSvgDiagram } from "./svg-diagram-bounds.ts"

type Measurement = () => (() => void) | undefined
const pending = new Set<Measurement>()
let frame: number | undefined

function schedule(measure: Measurement) {
  pending.add(measure)
  frame ??= requestAnimationFrame(() => {
    frame = undefined
    const batch = [...pending]
    pending.clear()
    // Flush all reads before changing SVG dimensions, so diagrams on the same page share layout.
    for (const apply of batch.map(read => read())) apply?.()
  })
}

export function observeSvgDiagram(svg: SVGSVGElement, onReady: () => void, onError: () => void) {
  const { x, y, width, height } = svg.viewBox.baseVal
  const original = { x, y, width, height }
  let previous: string | undefined
  let active = true

  function measure() {
    try {
      const drawing = measureSvgDiagram(svg, original)
      if (!drawing) return
      const { x, y, width, height } = diagramViewBox(original, drawing)
      const viewBox = [x, y, width, height].join(" ")
      if (previous === viewBox) return
      return () => {
        if (!active) return
        const first = previous === undefined
        previous = viewBox
        svg.setAttribute("viewBox", viewBox)
        svg.setAttribute("width", String(width))
        svg.setAttribute("height", String(height))
        if (first) onReady()
      }
    } catch {
      return () => {
        if (!active) return
        stop()
        onError()
      }
    }
  }

  const update = () => schedule(measure)
  const resize = new ResizeObserver(update)
  // SVG graphics report their own bounds even when a label grows inside a fixed viewport.
  resize.observe(svg)
  for (const child of svg.children) {
    if (child instanceof SVGGraphicsElement && !(child instanceof SVGDefsElement)) resize.observe(child)
  }
  svg.ownerDocument.fonts.addEventListener("loadingdone", update)
  update()

  function stop() {
    active = false
    pending.delete(measure)
    resize.disconnect()
    svg.ownerDocument.fonts.removeEventListener("loadingdone", update)
    if (!pending.size && frame !== undefined) {
      cancelAnimationFrame(frame)
      frame = undefined
    }
  }
  return stop
}
