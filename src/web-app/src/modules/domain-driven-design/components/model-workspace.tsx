import { useContext, useEffect, useId, useMemo, useRef, useState } from "react"
import { Maximize, PanelRightClose, PanelRightOpen, ZoomIn, ZoomOut } from "lucide-react"

import { ModelFieldsPanel, type FieldActions } from "@/modules/domain-driven-design/components/model-fields-panel"
import { Button } from "@/components/ui/button"
import { Label } from "@/components/ui/label"
import { Sheet, SheetContent, SheetDescription, SheetHeader, SheetTitle } from "@/components/ui/sheet"
import type { Concept, DomainModel } from "@/modules/domain-driven-design/domain/model"
import { useIsMobile } from "@/hooks/use-mobile"
import { WorkspaceDiagramRenderer } from "@/lib/workspace-diagram-renderer"
import { createModelDiagram, selectModelConcepts } from "@/modules/domain-driven-design/viewmodels/model-diagram"

function fitClassCompartments(svg: SVGSVGElement) {
  // Class text can finish measuring after Mermaid draws its outline. Fit that outline to the rendered rows.
  const namespace = "http://www.w3.org/2000/svg"
  const boxes = new Map<string, { x: number; y: number; width: number; height: number }>()
  svg.querySelectorAll<SVGGElement>("g.node").forEach((node) => {
    // Decode escaped member punctuation as text after parsing, so SQL types keep their spelling.
    const textNodes = document.createTreeWalker(node, NodeFilter.SHOW_TEXT)
    while (textNodes.nextNode()) {
      const text = textNodes.currentNode
      text.textContent = text.textContent?.replace(/&#(\d+);/g, (_, code: string) => String.fromCodePoint(Number(code))) ?? ""
    }
    node.querySelector(".outer-path")?.remove()
    node.querySelectorAll(".divider").forEach((divider) => divider.remove())
    const bounds = node.getBBox()
    const outline = document.createElementNS(namespace, "rect")
    outline.setAttribute("class", "basic label-container")
    outline.setAttribute("x", String(bounds.x - 12))
    outline.setAttribute("y", String(bounds.y - 12))
    outline.setAttribute("width", String(bounds.width + 24))
    outline.setAttribute("height", String(bounds.height + 24))
    node.prepend(outline)
    const id = /classId-(N\d+)-/.exec(node.id)?.[1]
    const transform = node.transform.baseVal.consolidate()?.matrix
    if (id && transform) boxes.set(id, { x: bounds.x - 12 + transform.e, y: bounds.y - 12 + transform.f, width: bounds.width + 24, height: bounds.height + 24 })
    const members = node.querySelector<SVGGElement>(".members-group")
    if (members?.textContent?.trim()) {
      const top = members.getBBox().y + (members.transform.baseVal.consolidate()?.matrix.f ?? 0) - 7
      const divider = document.createElementNS(namespace, "line")
      divider.setAttribute("x1", String(bounds.x - 12))
      divider.setAttribute("x2", String(bounds.x + bounds.width + 12))
      divider.setAttribute("y1", String(top))
      divider.setAttribute("y2", String(top))
      node.append(divider)
    }
  })
  // Keep Mermaid's route and UML markers attached when a compartment grows.
  svg.querySelectorAll<SVGPathElement>("path[data-edge]").forEach((path) => {
    const ends = /^id_(N\d+)_(N\d+)_\d+$/.exec(path.dataset.id ?? "")
    if (!ends || !path.dataset.points) return
    const source = boxes.get(ends[1])
    const target = boxes.get(ends[2])
    if (!source || !target) return
    const points = JSON.parse(atob(path.dataset.points)) as { x: number; y: number }[]
    if (points.length < 2) return
    function boundary(box: NonNullable<typeof source>, toward: { x: number; y: number }) {
      const center = { x: box.x + box.width / 2, y: box.y + box.height / 2 }
      const dx = toward.x - center.x
      const dy = toward.y - center.y
      const scale = Math.min(dx ? box.width / 2 / Math.abs(dx) : Infinity, dy ? box.height / 2 / Math.abs(dy) : Infinity)
      return Number.isFinite(scale) ? { x: center.x + dx * scale, y: center.y + dy * scale } : center
    }
    const start = boundary(source, points[1])
    const end = boundary(target, points[points.length - 2])
    function offset(point: { x: number; y: number }, toward: { x: number; y: number }, distance: number) {
      const length = Math.hypot(toward.x - point.x, toward.y - point.y)
      return length ? { x: point.x + (toward.x - point.x) * distance / length, y: point.y + (toward.y - point.y) * distance / length } : point
    }
    const first = path.getAttribute("marker-start")?.includes("composition") ? offset(start, points[1], 17) : start
    const last = path.getAttribute("marker-end")?.includes("dependency") ? offset(end, points[points.length - 2], 6) : end
    points[0] = first
    points[points.length - 1] = last
    path.setAttribute("d", points.map((point, index) => `${index ? "L" : "M"}${point.x},${point.y}`).join(" "))
  })
}

export function ModelWorkspace({ concepts, model, initialId, ...actions }: FieldActions & { concepts: Concept[]; model: DomainModel; initialId?: string }) {
  const root = concepts.find((concept) => concept.id === initialId) ?? concepts.find((concept) => concept.kind === "AggregateRoot") ?? concepts[0]
  const loadRenderer = useContext(WorkspaceDiagramRenderer)
  const [expanded, setExpanded] = useState(false)
  const [showFields, setShowFields] = useState(true)
  const diagramConcepts = useMemo(() => selectModelConcepts(concepts, model.relationships, root?.id, expanded), [concepts, expanded, model.relationships, root?.id])
  const diagram = useMemo(() => createModelDiagram(diagramConcepts, model.relationships, model.fields, showFields), [diagramConcepts, model.relationships, model.fields, showFields])
  const [selectedId, setSelectedId] = useState(root?.id ?? "")
  const [inspectorOpen, setInspectorOpen] = useState(true)
  const [mobileOpen, setMobileOpen] = useState(false)
  const [zoom, setZoom] = useState(1)
  const [error, setError] = useState("")
  const [loading, setLoading] = useState(true)
  const [revision, setRevision] = useState(0)
  const host = useRef<HTMLDivElement>(null)
  const selectionId = useId()
  const renderId = useRef(0)
  const isMobile = useIsMobile()
  const selected = concepts.find((concept) => concept.id === selectedId) ?? root

  useEffect(() => {
    let cancelled = false
    const diagramId = selectionId.replace(/[^a-zA-Z0-9_-]/g, "") + "-" + ++renderId.current
    setLoading(true)
    setError("")
    if (concepts.length === 0) { host.current?.replaceChildren(); setLoading(false); return }
    if (!loadRenderer) {
      setError("The diagram renderer is unavailable. Use the definition selector to inspect fields.")
      setLoading(false)
      return
    }
    void loadRenderer().then(async (mermaid) => {
      if (cancelled) return
      const rowSpacing = Math.max(32, ...Object.entries(diagram.memberCounts).filter(([id]) => id !== root?.id).map(([, count]) => count * 24 + 32))
      // Mermaid's unified class renderer reads spacing from the state configuration.
      mermaid.initialize({ startOnLoad: false, securityLevel: "strict", htmlLabels: false, layout: "dagre", theme: "base", look: "classic", fontFamily: "Segoe UI, Arial, sans-serif", fontSize: 13, suppressErrorRendering: true, state: { nodeSpacing: rowSpacing, rankSpacing: 80 }, class: { htmlLabels: false, hideEmptyMembersBox: true, nodeSpacing: rowSpacing, rankSpacing: 80, diagramPadding: 16 } })
      // Measure with the same font and styles used by the displayed class compartments.
      const staging = document.createElement("div")
      staging.className = "model-diagram"
      staging.style.cssText = "position:fixed;inset:0;opacity:0;pointer-events:none;z-index:-1"
      document.body.append(staging)
      let svg: string
      try { ({ svg } = await mermaid.render(`model-${diagramId}`, diagram.source, staging)) }
      finally { staging.remove() }
      if (cancelled || !host.current) return
      host.current.innerHTML = svg
      host.current.querySelectorAll<SVGElement>("g.node").forEach((element) => {
        const node = diagram.nodes.find((item) => element.id.includes(`classId-${item.id}-`))
        if (!node) return
        element.dataset.modelConceptId = node.concept.id
        element.dataset.kind = node.concept.kind ?? "Unclassified"
        element.setAttribute("tabindex", "0")
        element.setAttribute("role", "button")
        element.setAttribute("aria-label", `Inspect ${node.concept.name} fields`)
      })
      const svgElement = host.current.querySelector("svg")
      if (svgElement) fitClassCompartments(svgElement)
      const viewport = host.current.parentElement
      if (svgElement && viewport) {
        // Exclude renderer definitions from the visible graph's fit calculation.
        const graphBounds = svgElement.querySelector<SVGGElement>("g.root")?.getBBox()
        if (graphBounds && graphBounds.width > 0 && graphBounds.height > 0) {
          svgElement.setAttribute("viewBox", `${graphBounds.x - 16} ${graphBounds.y - 16} ${graphBounds.width + 32} ${graphBounds.height + 32}`)
          svgElement.setAttribute("width", String(graphBounds.width + 32))
          svgElement.setAttribute("height", String(graphBounds.height + 32))
        }
        const bounds = svgElement.viewBox.baseVal
        const scale = Math.min(1, (viewport.clientWidth - 40) / bounds.width, (window.innerHeight * 0.6) / bounds.height)
        setZoom(Math.max(0.2, Math.floor(scale * 100) / 100))
      }
      setLoading(false)
    }).catch(() => { if (!cancelled) { setError("The model could not be rendered. Use the definition selector to inspect fields."); setLoading(false) } })
    return () => { cancelled = true }
  }, [diagram, revision, concepts.length, root?.id, selectionId, loadRenderer])

  useEffect(() => {
    host.current?.querySelectorAll<SVGElement>("g.node").forEach((element) => {
      const active = element.dataset.modelConceptId === selected?.id
      element.dataset.selected = String(active)
      element.setAttribute("aria-pressed", String(active))
    })
  }, [selected?.id, loading])

  function select(id: string) { setSelectedId(id); setInspectorOpen(true); if (isMobile) setMobileOpen(true) }
  function fit() {
    const svg = host.current?.querySelector("svg")
    const viewport = host.current?.parentElement
    if (svg && viewport) setZoom(Math.max(0.2, Math.min(1, (viewport.clientWidth - 40) / svg.viewBox.baseVal.width, (window.innerHeight * 0.6) / svg.viewBox.baseVal.height)))
  }
  const inspector = selected && <ModelFieldsPanel key={selected.id} concept={selected} model={model} onSelect={select} {...actions} />
  return (
    <section aria-label="Domain model" className="model-workspace overflow-hidden rounded-xl border bg-card ">
      <div className="flex flex-wrap items-center justify-between gap-3 border-b p-4">
        <div className="space-y-1"><h2 className="text-base font-semibold">{root ? `${root.name} UML model` : "UML model"}</h2><p className="text-xs text-muted-foreground">{diagramConcepts.length} definitions / {diagram.edgeCount} connections. Select a class to edit its fields.</p></div>
        <div className="flex items-center gap-1"><Button size="icon-sm" variant="ghost" aria-label="Zoom out" disabled={zoom <= 0.2} onClick={() => setZoom((value) => Math.max(0.2, value - 0.2))}><ZoomOut /></Button><span className="w-10 text-center text-xs tabular-nums text-muted-foreground">{Math.round(zoom * 100)}%</span><Button size="icon-sm" variant="ghost" aria-label="Zoom in" disabled={zoom >= 2} onClick={() => setZoom((value) => Math.min(2, value + 0.2))}><ZoomIn /></Button><Button size="icon-sm" variant="ghost" aria-label="Fit model" onClick={fit}><Maximize /></Button><Button size="icon-sm" variant="outline" aria-label={inspectorOpen && !isMobile ? "Hide field inspector" : "Open field inspector"} aria-expanded={isMobile ? mobileOpen : inspectorOpen} disabled={!selected} onClick={() => isMobile ? setMobileOpen(true) : setInspectorOpen(!inspectorOpen)}>{inspectorOpen && !isMobile ? <PanelRightClose /> : <PanelRightOpen />}</Button></div>
      </div>
      <div className={`model-workspace-grid grid min-w-0 ${inspectorOpen ? "model-workspace-inspecting" : ""}`}>
        <div className="min-w-0">
          <div className="flex flex-wrap items-center gap-x-5 gap-y-2 border-b bg-muted/20 px-4 py-3 text-xs text-muted-foreground"><span className="flex items-center gap-2"><span aria-hidden="true">◆</span>Composition</span><span className="flex items-center gap-2"><span aria-hidden="true">→</span>Reference</span><div className="ml-auto flex flex-wrap gap-1"><Button size="sm" variant="ghost" className="h-7 text-xs" aria-pressed={showFields} onClick={() => setShowFields(!showFields)}>{showFields ? "Hide fields" : "Show fields"}</Button><Button size="sm" variant={expanded ? "secondary" : "ghost"} className="h-7 text-xs" aria-pressed={expanded} onClick={() => setExpanded(!expanded)}>{expanded ? "Direct dependencies" : "All dependencies"}</Button></div></div>
          <div className="model-diagram relative min-h-80 overflow-auto bg-muted/10 p-5" style={{ maxHeight: "70vh" }} role="region" aria-label="Dependency graph" tabIndex={0}>
            {loading && <p role="status" className="text-sm text-muted-foreground">Rendering model...</p>}
            {error && <div role="alert" className="space-y-3"><p className="text-sm text-destructive">{error}</p><Button size="sm" variant="outline" onClick={() => setRevision((value) => value + 1)}>Retry diagram</Button></div>}
            {concepts.length === 0 && <p className="text-sm text-muted-foreground">No definitions match this view.</p>}
            <div ref={host} className={loading || error ? "invisible w-fit" : "w-fit"} style={{ zoom }} onClick={(event) => { const node = (event.target as Element).closest<SVGElement>("[data-model-concept-id]"); if (node?.dataset.modelConceptId) select(node.dataset.modelConceptId) }} onKeyDown={(event) => { if (event.key !== "Enter" && event.key !== " ") return; const node = (event.target as Element).closest<SVGElement>("[data-model-concept-id]"); if (node?.dataset.modelConceptId) { event.preventDefault(); select(node.dataset.modelConceptId) } }} />
          </div>
          {selected && <div className="flex min-w-0 flex-wrap items-center gap-3 border-t p-4"><Label htmlFor={selectionId} className="text-xs text-muted-foreground">Inspect definition</Label><select id={selectionId} className="h-9 min-w-0 flex-1 rounded-md border bg-background px-2 text-sm outline-none focus-visible:ring-2 focus-visible:ring-ring" value={selected.id} onChange={(event) => select(event.target.value)}>{concepts.map((concept) => <option key={concept.id} value={concept.id}>{concept.name}</option>)}</select><Button size="sm" variant="outline" onClick={() => select(selected.id)}>Open fields</Button></div>}
        </div>
        {!isMobile && inspectorOpen && <aside aria-label="Field inspector" className="max-h-[80vh] min-w-0 overflow-y-auto border-t bg-muted/15 md:border-t-0 md:border-l">{inspector}</aside>}
      </div>
      {isMobile && <Sheet open={mobileOpen && Boolean(selected)} onOpenChange={setMobileOpen}><SheetContent side="right" className="w-full overflow-y-auto sm:max-w-sm"><SheetHeader className="pb-0"><SheetTitle>Field inspector</SheetTitle><SheetDescription>Select a field to view its type and constraints.</SheetDescription></SheetHeader>{inspector}</SheetContent></Sheet>}
    </section>
  )
}
