type Bounds = Pick<DOMRectReadOnly, "x" | "y" | "width" | "height">

const graphics = "circle,ellipse,foreignObject,g,image,line,path,polygon,polyline,rect,svg,text,use"
const definitions = "clipPath,defs,marker,mask,pattern,symbol"
const markerShapes = "circle,ellipse,line,path,polygon,polyline,rect"

function union(a: Bounds, b: Bounds): Bounds {
  const x = Math.min(a.x, b.x)
  const y = Math.min(a.y, b.y)
  return { x, y, width: Math.max(a.x + a.width, b.x + b.width) - x, height: Math.max(a.y + a.height, b.y + b.height) - y }
}

function pad({ x, y, width, height }: Bounds, horizontal: number, vertical = horizontal): Bounds {
  return { x: x - horizontal, y: y - vertical, width: width + 2 * horizontal, height: height + 2 * vertical }
}

function transform({ x, y, width, height }: Bounds, matrix: DOMMatrix): Bounds {
  const points = [new DOMPoint(x, y), new DOMPoint(x + width, y), new DOMPoint(x, y + height),
    new DOMPoint(x + width, y + height)].map(point => point.matrixTransform(matrix))
  const left = Math.min(...points.map(point => point.x))
  const top = Math.min(...points.map(point => point.y))
  return { x: left, y: top, width: Math.max(...points.map(point => point.x)) - left,
    height: Math.max(...points.map(point => point.y)) - top }
}

function reference(svg: SVGSVGElement, url: string) {
  const id = /^url\(["']?[^#)"']*#([^)"']+)["']?\)$/.exec(url)?.[1]
  return id ? svg.querySelector(`#${CSS.escape(id)}`) : null
}

function strokeOutset(element: SVGGraphicsElement, style: CSSStyleDeclaration, halfStroke: number) {
  const join = element.matches("path,polygon,polyline") && style.strokeLinejoin.startsWith("miter")
    ? Number.parseFloat(style.strokeMiterlimit) || 1 : 1
  const cap = style.strokeLinecap === "square" ? Math.SQRT2 : 1
  return halfStroke * Math.max(join, cap)
}

function markerPaint(marker: SVGMarkerElement): Bounds | undefined {
  let bounds: Bounds | undefined
  for (const child of marker.children) {
    if (child.matches("title,desc")) continue
    // Keep the viewport fallback for markers whose paint needs transforms, effects or nested graphics.
    if (!(child instanceof SVGGraphicsElement) || !child.matches(markerShapes)) return
    const style = getComputedStyle(child)
    if (style.display === "none" || style.visibility !== "visible") continue
    if (style.transform !== "none" || style.filter !== "none" || style.vectorEffect !== "none" ||
        style.markerStart !== "none" || style.markerMid !== "none" || style.markerEnd !== "none") return
    const halfStroke = style.stroke === "none" ? 0 : (Number.parseFloat(style.strokeWidth) || 0) / 2
    const painted = pad(child.getBBox(), strokeOutset(child, style, halfStroke))
    bounds = bounds ? union(bounds, painted) : painted
  }
  return bounds
}

function radiusFrom({ x, y, width, height }: Bounds, refX: number, refY: number, sx = 1, sy = 1) {
  return Math.hypot(sx * Math.max(Math.abs(x - refX), Math.abs(x + width - refX)),
    sy * Math.max(Math.abs(y - refY), Math.abs(y + height - refY)))
}

function markerRadius(marker: SVGMarkerElement) {
  const { width, height, x, y } = marker.viewBox.baseVal
  const w = marker.markerWidth.baseVal.value
  const h = marker.markerHeight.baseVal.value
  const refX = marker.refX.baseVal.value
  const refY = marker.refY.baseVal.value
  const paint = markerPaint(marker)
  const viewport = { x: 0, y: 0, width: w, height: h }
  if (width <= 0 || height <= 0) return radiusFrom(paint ?? viewport, refX, refY)

  const { align, meetOrSlice } = marker.preserveAspectRatio.baseVal
  const uniform = meetOrSlice === 2 ? Math.max(w / width, h / height) : Math.min(w / width, h / height)
  const sx = align === 1 ? w / width : uniform
  const sy = align === 1 ? h / height : uniform
  if (paint) return radiusFrom(paint, refX, refY, sx, sy)
  const cx = (refX - x) * sx + (align > 1 ? (w - width * sx) * ((align - 2) % 3) / 2 : 0)
  const cy = (refY - y) * sy + (align > 1 ? (h - height * sy) * Math.floor((align - 2) / 3) / 2 : 0)
  return radiusFrom(viewport, cx, cy)
}

function smoothLinkStroke(geometry: Bounds, style: CSSStyleDeclaration, halfStroke: number) {
  if (style.strokeLinecap !== "butt" || style.vectorEffect !== "none") return
  const path = /^path\("M (.+) C (.+)"\)$/.exec(style.getPropertyValue("d"))
  if (!path) return
  const start = path[1].split(/[\s,]+/).map(Number)
  const curve = path[2].split(/[\s,]+/).map(Number)
  if (start.length !== 2 || curve.length !== 6 || ![...start, ...curve].every(Number.isFinite)) return
  const [x0, y0] = start
  const [x1, y1, x2, y2, x3, y3] = curve
  const direction = Math.sign(x3 - x0)
  const run = Math.min(direction * (x1 - x0), direction * (x3 - x2))
  if (run <= 0 || direction * (x2 - x1) < 0 || y0 !== y1 || y2 !== y3) return

  // Sankey links are single cubics with horizontal end tangents. The derivative gives an upper
  // bound on the slope, so a thick stroke can expand much less horizontally than vertically.
  const rise = Math.abs(y3 - y0)
  return pad(geometry, halfStroke * rise / Math.hypot(run, rise), halfStroke)
}

function paintedGeometry(svg: SVGSVGElement, element: SVGGraphicsElement, geometry: Bounds,
  style: CSSStyleDeclaration, screen: DOMMatrix, markerRadii: Map<SVGMarkerElement, number>) {
  const strokeWidth = Number.parseFloat(style.strokeWidth) || 0
  const inverse = style.vectorEffect === "non-scaling-stroke" ? screen.inverse() : undefined
  const scale = inverse ? Math.max(Math.hypot(inverse.a, inverse.c), Math.hypot(inverse.b, inverse.d)) : 1
  const halfStroke = style.stroke === "none" ? 0 : strokeWidth * scale / 2
  const smoothStroke = halfStroke && element instanceof SVGPathElement ? smoothLinkStroke(geometry, style, halfStroke) : undefined
  let painted = smoothStroke ?? pad(geometry, strokeOutset(element, style, halfStroke))

  // Marker orientation follows the path. A radius around any vertex encloses the marker at every angle.
  for (const url of new Set([style.markerStart, style.markerMid, style.markerEnd])) {
    const marker = reference(svg, url)
    if (!(marker instanceof SVGMarkerElement)) continue
    const radius = markerRadii.get(marker) ?? markerRadius(marker)
    markerRadii.set(marker, radius)
    const units = marker.markerUnits.baseVal === SVGMarkerElement.SVG_MARKERUNITS_STROKEWIDTH ? strokeWidth * scale : 1
    painted = union(painted, pad(geometry, radius * units))
  }
  return painted
}

function filterRegion(filter: SVGFilterElement, box: Bounds, viewport: Bounds): Bounds {
  const objectUnits = filter.filterUnits.baseVal === 2
  const base = objectUnits ? box : viewport
  function length({ baseVal }: SVGAnimatedLength, dimension: number, origin = 0) {
    if (baseVal.unitType === SVGLength.SVG_LENGTHTYPE_PERCENTAGE) return origin + baseVal.valueInSpecifiedUnits * dimension / 100
    return objectUnits ? origin + baseVal.valueInSpecifiedUnits * dimension : baseVal.value
  }
  return { x: length(filter.x, base.width, base.x), y: length(filter.y, base.height, base.y),
    width: length(filter.width, base.width), height: length(filter.height, base.height) }
}

function includeFilters(svg: SVGSVGElement, viewport: Bounds, geometry: Bounds, painted: Bounds, style: string) {
  for (const [effect] of style.matchAll(/(?:url|drop-shadow|blur)\((?:[^()]|\([^()]*\))*\)/g)) {
    const filter = reference(svg, effect)
    if (filter instanceof SVGFilterElement) {
      // The SVG filter region clips the output, including displaced or blurred content.
      painted = union(painted, filterRegion(filter, geometry, viewport))
    }
    const lengths = (effect.match(/-?(?:\d+\.?\d*|\.\d+)px/g) ?? []).map(Number.parseFloat)
    if (effect.startsWith("blur(")) painted = pad(painted, 4 * (lengths[0] ?? 0))
    if (effect.startsWith("drop-shadow(")) {
      const [x = 0, y = 0, blur = 0] = lengths
      const { width, height } = painted
      painted = union(painted, pad({ x: painted.x + x, y: painted.y + y, width, height }, 4 * blur))
    }
  }
  return painted
}

function offRangeToday(svg: SVGSVGElement, viewport: Bounds, toSvg: DOMMatrix) {
  if (svg.getAttribute("aria-roledescription") !== "gantt" || viewport.width <= 0) return
  const today = svg.querySelector<SVGGElement>("g.today")
  const screen = today?.getScreenCTM()
  if (!today || !screen) return
  const marker = transform(today.getBBox(), toSvg.multiply(screen))
  if (marker.x + marker.width < viewport.x || marker.x > viewport.x + viewport.width) return today
}

export function measureSvgDiagram(svg: SVGSVGElement, viewport: Bounds): Bounds | undefined {
  const matrix = svg.getScreenCTM()?.inverse()
  if (!matrix || !Number.isFinite(matrix.a) || svg.getClientRects().length === 0) return

  // Chromium omits strokes and markers from getBBox. An off-range Gantt overlay also requires
  // measuring the drawing without the root bounding box, which already includes that overlay.
  const today = offRangeToday(svg, viewport, matrix)
  const markerRadii = new Map<SVGMarkerElement, number>()
  let bounds: Bounds | undefined = today ? undefined : svg.getBBox()
  for (const element of svg.querySelectorAll(graphics)) {
    if (!(element instanceof SVGGraphicsElement) || element.closest(definitions) || today?.contains(element)) continue
    const style = getComputedStyle(element)
    if (style.visibility !== "visible" || style.display === "none") continue
    const group = element.matches("g,svg")
    if (style.filter === "none" && (group || (!today &&
      style.stroke === "none" && style.markerStart === "none" && style.markerMid === "none" && style.markerEnd === "none"))) continue
    const screen = element.getScreenCTM()
    if (!screen) continue
    const geometry = element.getBBox()
    const painted = group ? geometry : paintedGeometry(svg, element, geometry, style, screen, markerRadii)
    const fitted = transform(includeFilters(svg, viewport, geometry, painted, style.filter), matrix.multiply(screen))
    bounds = bounds ? union(bounds, fitted) : fitted
  }

  if (!bounds || ![bounds.x, bounds.y, bounds.width, bounds.height].every(Number.isFinite)) throw new Error("Diagram bounds are unavailable.")
  return bounds
}

export function diagramViewBox(original: Bounds, measured: Bounds): Bounds {
  const hasOriginal = original.width > 0 && original.height > 0
  const epsilon = 0.01
  if (hasOriginal && measured.x >= original.x - epsilon && measured.y >= original.y - epsilon &&
    measured.x + measured.width <= original.x + original.width + epsilon &&
    measured.y + measured.height <= original.y + original.height + epsilon) return original

  // Round outward to avoid losing an edge to fractional SVG or layout pixels.
  const x = Math.floor(measured.x)
  const y = Math.floor(measured.y)
  return { x, y, width: Math.max(1, Math.ceil(measured.x + measured.width) - x),
    height: Math.max(1, Math.ceil(measured.y + measured.height) - y) }
}
