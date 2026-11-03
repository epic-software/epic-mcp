import type { Concept } from "../domain/model.ts"

export interface ConceptSegment {
  text: string
  concept?: Concept
}

function plural(term: string): string {
  if (/[^aeiou]y$/i.test(term)) return `${term.slice(0, -1)}ies`
  return /(?:s|x|z|ch|sh)$/i.test(term) ? `${term}es` : `${term}s`
}

export function createConceptMatcher(concepts: Concept[]): (text: string) => ConceptSegment[] {
  const terms = new Map<string, Concept>()
  const usable = concepts.filter((concept) => concept.name.trim() && concept.definition.trim())
  for (const concept of usable) terms.set(plural(concept.name.trim()).toLowerCase(), concept)
  // An explicit term takes precedence over a generated plural of another term.
  for (const concept of usable) terms.set(concept.name.trim().toLowerCase(), concept)
  const names = [...terms.keys()].sort((left, right) => right.length - left.length)
  const escaped = names.map((name) => name.replace(/[.*+?^${}()|[\]\\]/g, "\\$&"))
  const pattern = escaped.length ? new RegExp(`(?<![\\p{L}\\p{N}_])(?:${escaped.join("|")})(?![\\p{L}\\p{N}_])`, "giu") : null
  return (text) => {
    if (!pattern) return [{ text }]
    const segments: ConceptSegment[] = []
    let offset = 0
    for (const match of text.matchAll(pattern)) {
      const index = match.index!
      if (index > offset) segments.push({ text: text.slice(offset, index) })
      segments.push({ text: match[0], concept: terms.get(match[0].toLowerCase()) })
      offset = index + match[0].length
    }
    if (offset < text.length || !segments.length) segments.push({ text: text.slice(offset) })
    return segments
  }
}
