import type { Concept, ConceptRelationship } from "./model.ts"

export interface StructureItem {
  concept: Concept
  membership: "Owned" | "Referenced"
  paths: string[]
}

export function describeConceptStructure(rootId: string, concepts: Concept[], relationships: ConceptRelationship[]): StructureItem[] {
  const root = concepts.find((concept) => concept.id === rootId)
  if (!root) return []
  const definitions = new Map(concepts.filter((concept) => concept.contextId === root.contextId).map((concept) => [concept.id, concept]))
  const outgoing = new Map<string, ConceptRelationship[]>()
  for (const edge of relationships.filter((item) => item.contextId === root.contextId)) {
    outgoing.set(edge.sourceId, [...(outgoing.get(edge.sourceId) ?? []), edge])
  }
  const result = new Map<string, StructureItem>()
  // Follow owned composition and shared content, but stop at another aggregate boundary.
  function visit(id: string, owned: boolean, path: string[], ancestors: Set<string>) {
    for (const edge of outgoing.get(id) ?? []) {
      const target = definitions.get(edge.targetId)
      if (!target || ancestors.has(target.id)) continue
      const nextPath = [...path, edge.role]
      const isOwned = owned && edge.kind === "Contains"
      const existing = result.get(target.id)
      const label = nextPath.join(" / ")
      if (existing) {
        if (isOwned) existing.membership = "Owned"
        if (!existing.paths.includes(label)) existing.paths.push(label)
      } else {
        result.set(target.id, { concept: target, membership: isOwned ? "Owned" : "Referenced", paths: [label] })
      }
      if (target.kind !== "AggregateRoot") visit(target.id, isOwned, nextPath, new Set([...ancestors, target.id]))
    }
  }
  visit(rootId, true, [], new Set([rootId]))
  return [...result.values()].sort((a, b) => a.membership === b.membership
    ? a.concept.name.localeCompare(b.concept.name)
    : a.membership === "Owned" ? -1 : 1)
}
