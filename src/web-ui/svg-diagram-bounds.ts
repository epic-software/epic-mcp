type Bounds = Pick<DOMRectReadOnly, "x" | "y" | "width" | "height">

const graphics = "circle,ellipse,foreignObject,g,image,line,path,polygon,polyline,rect,svg,text,use"
const definitions = "clipPath,defs,marker,mask,pattern,symbol"

function union(a: Bounds, b: Bounds): Bounds {
  const x = Math.min(a.x, b.x)
  const y = Math.min(a.y, b.y)
  return { x, y, width: Math.max(a.x + a.width, b.x + b.width) - x, height: Math.max(a.y + a.height, b.y + b.height) - y }
}

function pad({ x, y, width, height }: Bounds, by: number): Bounds {
  return { x: x - by, y: y - by, width: width + 2 * by, height: height + 2 * by }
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

function markerRadius(marker: SVGMarkerElement) {
  const { width, height, x, y } = marker.viewBox.baseVal
  const w = marker.markerWidth.baseVal.value
  const h = marker.markerHeight.baseVal.value
  const refX = marker.refX.baseVal.value
  const refY = marker.refY.baseVal.value
  if (width <= 0 || height <= 0) return Math.hypot(Math.max(Math.abs(refX), Math.abs(w - refX)), Math.max(Math.abs(refY), Math.abs(h - refY)))

  const { align, meetOrSlice } = marker.preserveAspectRatio.baseVal
  const uniform = meetOrSlice === 2 ? Math.max(w / width, h / height) : Math.min(w / width, h / height)
  const sx = align === 1 ? w / width : uniform
  const sy = align === 1 ? h / height : uniform
  const cx = (refX - x) * sx + (align > 1 ? (w - width * sx) * ((align - 2) % 3) / 2 : 0)
  const cy = (refY - y) * sy + (align > 1 ? (h - height * sy) * Math.floor((align - 2) / 3) / 2 : 0)
  return Math.hypot(Math.max(Math.abs(cx), Math.abs(w - cx)), Math.max(Math.abs(cy), Math.abs(h - cy)))
}

function strokeAndMarkerPadding(svg: SVGSVGElement, element: SVGGraphicsElement, style: CSSStyleDeclaration, screen: DOMMatrix) {
  const strokeWidth = Number.parseFloat(style.strokeWidth) || 0
  const join = element.matches("path,polygon,polyline") && style.strokeLinejoin.startsWith("miter")
    ? Number.parseFloat(style.strokeMiterlimit) || 1 : 1
  const cap = style.strokeLinecap === "square" ? Math.SQRT2 : 1
  const inverse = style.vectorEffect === "non-scaling-stroke" ? screen.inverse() : undefined
  const scale = inverse ? Math.max(Math.hypot(inverse.a, inverse.c), Math.hypot(inverse.b, inverse.d)) : 1
  let outset = style.stroke === "none" ? 0 : strokeWidth * scale * Math.max(join, cap) / 2

  // Marker orientation follows the path. A radius around any vertex encloses the marker at every angle.
  for (const url of new Set([style.markerStart, style.markerMid, style.markerEnd])) {
    const marker = reference(svg, url)
    if (marker instanceof SVGMarkerElement) {
      const units = marker.markerUnits.baseVal === 2 ? 1 : strokeWidth * scale
      outset = Math.max(outset, markerRadius(marker) * units)
    }
  }
  return outset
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
      painted = union(painted, pad({ ...painted, x: painted.x + x, y: painted.y + y }, 4 * blur))
    }
  }
  return painted
}

export function measureSvgDiagram(svg: SVGSVGElement, viewport: Bounds): Bounds | undefined {
  const matrix = svg.getScreenCTM()?.inverse()
  if (!matrix || !Number.isFinite(matrix.a) || svg.getClientRects().length === 0) return

  // Browser getBBox gives geometry in SVG units. Chromium currently omits strokes and markers even
  // with the SVG 2 options, so account for Mermaid's paint separately without projecting screen rectangles.
  let bounds: Bounds = svg.getBBox()
  for (const element of svg.querySelectorAll(graphics)) {
    if (!(element instanceof SVGGraphicsElement) || element.closest(definitions)) continue
    const style = getComputedStyle(element)
    if (style.visibility !== "visible" || style.display === "none") continue
    if (style.filter === "none" && (element.matches("g,svg") ||
      (style.stroke === "none" && style.markerStart === "none" && style.markerMid === "none" && style.markerEnd === "none"))) continue
    const screen = element.getScreenCTM()
    if (!screen) continue
    const geometry = element.getBBox()
    const outset = element.matches("g,svg") ? 0 : strokeAndMarkerPadding(svg, element, style, screen)
    const painted = includeFilters(svg, viewport, geometry, pad(geometry, outset), style.filter)
    bounds = union(bounds, transform(painted, matrix.multiply(screen)))
  }

  if (![bounds.x, bounds.y, bounds.width, bounds.height].every(Number.isFinite)) throw new Error("Diagram bounds are unavailable.")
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
