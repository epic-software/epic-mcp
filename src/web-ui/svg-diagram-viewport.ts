import { diagramViewBox, measureSvgDiagram } from "./svg-diagram-bounds.ts"

type Measurement = () => (() => void) | undefined
const pending = new Set<Measurement>()
const maxConsecutiveFits = 4
const fittedAttributes = new Set(["viewBox", "width", "height"])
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

export function observeSvgDiagram(svg: SVGSVGElement, pane: HTMLElement, onLayout: (overflows: boolean) => void, onError: () => void) {
  const { x, y, width, height } = svg.viewBox.baseVal
  const original = { x, y, width, height }
  let previous: string | undefined
  let paneWidth = 0
  let overflows: boolean | undefined
  let fits = 0
  let active = true

  function measure() {
    try {
      const availableWidth = pane.clientWidth
      if (availableWidth !== paneWidth) {
        paneWidth = availableWidth
        fits = 0
      }
      // Percentage-sized SVG geometry can grow in response to every viewBox write.
      if (fits >= maxConsecutiveFits) return
      const drawing = measureSvgDiagram(svg, original)
      if (!drawing) return
      const { x, y, width, height } = diagramViewBox(original, drawing)
      const viewBox = [x, y, width, height].join(" ")
      const tooWide = width > availableWidth + 0.5
      const changed = previous !== viewBox
      if (!changed) fits = 0
      if (!changed && tooWide === overflows) return
      return () => {
        if (!active) return
        if (changed) {
          fits++
          previous = viewBox
          svg.setAttribute("viewBox", viewBox)
          svg.setAttribute("width", String(width))
          svg.setAttribute("height", String(height))
        }
        if (tooWide !== overflows) {
          overflows = tooWide
          onLayout(tooWide)
        }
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
  const invalidate = () => {
    fits = 0
    update()
  }
  const resize = new ResizeObserver(update)
  resize.observe(pane)
  resize.observe(svg)
  // SVG graphics report their own bounds even when a label grows inside a fixed viewport.
  for (const child of svg.children) {
    if (child instanceof SVGGraphicsElement && !(child instanceof SVGDefsElement)) resize.observe(child)
  }
  const mutations = new MutationObserver(records => {
    // Let content edits restart a fit that hit the limit, without restarting it on our own writes.
    if (records.some(({ target, attributeName }) => target !== svg || !fittedAttributes.has(attributeName ?? ""))) invalidate()
  })
  mutations.observe(svg, { attributes: true, childList: true, characterData: true, subtree: true })
  svg.ownerDocument.fonts.addEventListener("loadingdone", invalidate)
  update()

  function stop() {
    active = false
    pending.delete(measure)
    resize.disconnect()
    mutations.disconnect()
    svg.ownerDocument.fonts.removeEventListener("loadingdone", invalidate)
    if (!pending.size && frame !== undefined) {
      cancelAnimationFrame(frame)
      frame = undefined
    }
  }
  return stop
}
