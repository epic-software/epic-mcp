import { memo, useCallback, useEffect, useId, useMemo, useRef, useState, type ReactNode } from "react"
import { BookOpen } from "lucide-react"
import { Popover } from "radix-ui"

import type { DomainModel } from "@/modules/domain-driven-design/domain/model"
import { ConceptDefinitionsContext, useConceptDefinitions } from "@/modules/domain-driven-design/hooks/use-concept-definitions"
import { createConceptMatcher } from "@/modules/domain-driven-design/lib/concept-matching"
import { conceptHref } from "@/modules/domain-driven-design/lib/model-navigation"

export const ConceptText = memo(function ConceptText({ children, contextId }: { children: string; contextId?: string }) {
  const definitions = useConceptDefinitions()
  const matcher = definitions.matchers.get(contextId ?? definitions.contextId ?? "")
  const segments = useMemo(() => matcher?.(children), [children, matcher])
  if (!segments) return <>{children}</>
  return <>{segments.map((segment, index) => segment.concept
    ? <span key={index} data-concept-id={segment.concept.id} role="button" tabIndex={0} aria-description="Show concept definition" className="cursor-help rounded-xs underline decoration-primary/35 decoration-dotted underline-offset-4 outline-none hover:decoration-primary focus-visible:ring-2 focus-visible:ring-ring">{segment.text}</span>
    : segment.text)}</>
})

export function ConceptDefinitionsProvider({ model, contextId, pageKey, children }: { model: DomainModel | null; contextId?: string; pageKey: string; children: ReactNode }) {
  const index = useMemo(() => {
    const groups = new Map<string, NonNullable<typeof model>["concepts"]>()
    for (const concept of model?.concepts ?? []) {
      const group = groups.get(concept.contextId) ?? []
      group.push(concept)
      groups.set(concept.contextId, group)
    }
    return {
      matchers: new Map([...groups].map(([id, concepts]) => [id, createConceptMatcher(concepts)])),
      concepts: new Map(model?.concepts.map((concept) => [concept.id, concept])),
      contexts: new Map(model?.boundedContexts.map((context) => [context.id, context.name])),
    }
  }, [model?.concepts, model?.boundedContexts])
  const value = useMemo(() => ({ contextId, matchers: index.matchers }), [contextId, index.matchers])
  const [active, setActive] = useState<HTMLElement | null>(null)
  const anchor = useMemo(() => ({ current: active }), [active])
  const timer = useRef<number | undefined>(undefined)
  const descriptionId = useId()
  const concept = index.concepts.get(active?.dataset.conceptId ?? "")

  const cancelTimer = useCallback(() => window.clearTimeout(timer.current), [])
  const close = useCallback(() => { cancelTimer(); setActive(null) }, [cancelTimer])
  function termAt(target: EventTarget | null) {
    return target instanceof Element ? target.closest<HTMLElement>("[data-concept-id]") : null
  }
  function show(term: HTMLElement, immediately = false) {
    cancelTimer()
    if (immediately) setActive(term)
    else timer.current = window.setTimeout(() => setActive(term), 180)
  }
  function scheduleClose() { cancelTimer(); timer.current = window.setTimeout(() => setActive(null), 140) }

  useEffect(() => { close() }, [pageKey, close])
  useEffect(() => {
    function onScroll(event: Event) {
      if (!(event.target instanceof Element && event.target.closest("[data-concept-popup]"))) close()
    }
    window.addEventListener("scroll", onScroll, true)
    window.addEventListener("resize", close)
    return () => { cancelTimer(); window.removeEventListener("scroll", onScroll, true); window.removeEventListener("resize", close) }
  }, [close, cancelTimer])
  useEffect(() => {
    if (!active || !concept) return
    active.setAttribute("aria-describedby", descriptionId)
    return () => { active.removeAttribute("aria-describedby") }
  }, [active, concept, descriptionId])

  return (
    <ConceptDefinitionsContext.Provider value={value}>
      <div className="contents"
        onPointerOver={(event) => { const term = termAt(event.target); if (term && event.pointerType !== "touch") show(term); else if (event.target instanceof Element && event.target.closest("[data-concept-popup]")) cancelTimer() }}
        onPointerOut={(event) => { if (!termAt(event.target)) return; const next = event.relatedTarget; if (next instanceof Element && (termAt(next) === termAt(event.target) || next.closest("[data-concept-popup]"))) return; scheduleClose() }}
        onFocus={(event) => { const term = termAt(event.target); if (term) show(term, true) }}
        onBlur={(event) => { if (termAt(event.target)) scheduleClose() }}
        onClick={(event) => { const term = termAt(event.target); if (term) show(term, true) }}
        onKeyDown={(event) => { if (event.key === "Escape") close(); else if ((event.key === "Enter" || event.key === " ") && termAt(event.target)) { event.preventDefault(); show(termAt(event.target)!, true) } }}>
        {children}
        <Popover.Root open={Boolean(active && concept)} onOpenChange={(open) => { if (!open) close() }}>
          <Popover.Anchor virtualRef={anchor} />
          {concept && <Popover.Portal><Popover.Content role="tooltip" aria-label={`${concept.name} definition`} data-concept-popup="" side="top" sideOffset={8} collisionPadding={16} hideWhenDetached
            onOpenAutoFocus={(event) => event.preventDefault()} onCloseAutoFocus={(event) => event.preventDefault()}
            onFocusOutside={(event) => event.preventDefault()} onInteractOutside={(event) => { if (termAt(event.target)) event.preventDefault() }}
            onPointerEnter={cancelTimer} onPointerLeave={scheduleClose}
            className="z-50 max-h-[min(24rem,70svh)] w-80 max-w-[var(--radix-popover-content-available-width,calc(100vw-2rem))] overflow-y-auto rounded-xl border border-primary/25 bg-card p-4 text-card-foreground shadow-xl outline-none">
            <Popover.Title className="flex items-center gap-2 text-sm font-semibold"><BookOpen aria-hidden="true" className="size-4 shrink-0 text-primary" />{concept.name}<span className="ml-auto text-[10px] font-normal text-muted-foreground">{concept.reviewStatus}</span></Popover.Title>
            <Popover.Description id={descriptionId} className="mt-3 whitespace-pre-line text-sm leading-6">{concept.definition}</Popover.Description>
            <p className="mt-3 border-t pt-2 text-[11px] leading-5 text-muted-foreground">{index.contexts.get(concept.contextId)}</p>
            <a href={conceptHref(concept.contextId, concept.id)} onClick={close} className="mt-2 inline-block rounded-sm text-xs font-medium text-primary underline outline-none focus-visible:ring-2 focus-visible:ring-ring">Open definition</a>
          </Popover.Content></Popover.Portal>}
        </Popover.Root>
      </div>
    </ConceptDefinitionsContext.Provider>
  )
}
