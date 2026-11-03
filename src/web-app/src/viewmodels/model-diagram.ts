import type { Concept, ConceptField, ConceptRelationship } from "../domain/model.ts"

function label(value: string): string {
  // Encoded punctuation cannot introduce Mermaid statements or active content.
  return value.replace(/\s+/g, " ").replace(/[^\p{L}\p{N} _.,:()/-]/gu, (character) => `#${character.codePointAt(0)};`)
}

function member(value: string): string {
  // Parentheses and classifiers must stay text instead of becoming UML methods.
  return value.replace(/\s+/g, " ").replace(/[^\p{L}\p{N} _]/gu, (character) => `#${character.codePointAt(0)};`)
}

export function selectModelConcepts(concepts: Concept[], relationships: ConceptRelationship[], rootId: string | undefined, includeAll: boolean): Concept[] {
  if (includeAll || !rootId) return concepts
  const direct = new Set([rootId, ...relationships.filter((edge) => edge.sourceId === rootId).map((edge) => edge.targetId)])
  return concepts.filter((concept) => direct.has(concept.id))
}

export function createModelDiagram(concepts: Concept[], relationships: ConceptRelationship[], fields: ConceptField[] = [], showFields = true) {
  const nodes = [...concepts].sort((a, b) => a.id.localeCompare(b.id)).map((concept, index) => ({ id: `N${index}`, concept }))
  const byId = new Map(nodes.map((node) => [node.concept.id, node]))
  const edges = relationships.filter((edge) => byId.get(edge.sourceId)?.concept.contextId === edge.contextId && byId.get(edge.targetId)?.concept.contextId === edge.contextId)
    .sort((a, b) => a.sourceId.localeCompare(b.sourceId) || a.role.localeCompare(b.role))
  const lines = ["classDiagram", "direction LR", "accTitle: Domain UML class model", "accDescr: Classes list field names and types. Filled diamonds show composition. Arrows show references. Select a class to edit its fields."]
  const memberCounts: Record<string, number> = {}
  for (const node of nodes) {
    const start = lines.length
    lines.push(`  class ${node.id}["${label(node.concept.name)}"]`, `  class ${node.id} {`, `    <<${node.concept.kind ?? "Unclassified"}>>`)
    if (showFields) {
      for (const field of fields.filter((item) => item.conceptId === node.concept.id && item.contextId === node.concept.contextId).sort((a, b) => a.name.localeCompare(b.name))) {
        lines.push(`    ${member(field.name)} : ${member(field.dataType)}`)
      }
      for (const edge of edges.filter((item) => item.sourceId === node.concept.id)) {
        lines.push(`    ${member(edge.role)} : ${member(byId.get(edge.targetId)!.concept.name)}`)
      }
    }
    lines.push("  }")
    memberCounts[node.concept.id] = lines.length - start - 4
  }
  const seen = new Set<string>()
  for (const edge of edges) {
    const source = byId.get(edge.sourceId)
    const target = byId.get(edge.targetId)
    if (!source || !target || source.concept.contextId !== edge.contextId || target.concept.contextId !== edge.contextId) continue
    const key = `${source.id}:${target.id}:${edge.kind}`
    if (seen.has(key)) continue
    seen.add(key)
    lines.push(`  ${source.id} ${edge.kind === "Contains" ? "*--" : "-->"} ${target.id}`)
  }
  return { nodes, source: lines.join("\n"), edgeCount: seen.size, memberCounts }
}
