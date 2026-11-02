import { ValidationError, type Concept, type ConceptRelationship } from "./model.ts"

export interface StructureItem {
  concept: Concept
  membership: "Owned" | "Referenced"
  paths: string[]
}

export function validateRelationship(edge: ConceptRelationship, concepts: Concept[], relationships: ConceptRelationship[]) {
  const source = concepts.find((concept) => concept.id === edge.sourceId)
  const target = concepts.find((concept) => concept.id === edge.targetId)
  if (!source || !target || source.contextId !== edge.contextId || target.contextId !== edge.contextId) {
    throw new ValidationError("Both definitions must belong to the selected bounded context.")
  }
  if (edge.kind === "References") return
  if (!source.kind || (target.kind !== "Entity" && target.kind !== "ValueObject")) {
    throw new ValidationError("Only classified definitions can contain entities or value objects. Aggregate roots are referenced independently.")
  }
  if (source.kind === "ValueObject" && target.kind !== "ValueObject") {
    throw new ValidationError("A value object can contain other value objects, not identity-bearing entities.")
  }
  const others = relationships.filter((item) => !(item.sourceId === edge.sourceId && item.role === edge.role))
  if (target.kind === "Entity" && others.some((item) => item.kind === "Contains" && item.targetId === target.id && item.sourceId !== source.id)) {
    throw new ValidationError("An entity definition can have one containing definition. Use References for shared artifacts.")
  }
  const visited = new Set<string>()
  function reachesSource(id: string): boolean {
    if (id === source!.id) return true
    if (visited.has(id)) return false
    visited.add(id)
    return others.some((item) => item.kind === "Contains" && item.sourceId === id && reachesSource(item.targetId))
  }
  if (reachesSource(target.id)) throw new ValidationError("Containment cannot form a cycle.")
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
