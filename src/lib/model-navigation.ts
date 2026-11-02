export const contextHref = (id: string) => `#bounded-contexts/${encodeURIComponent(id)}`
export const conceptHref = (contextId: string, conceptId: string) => `${contextHref(contextId)}/concepts/${encodeURIComponent(conceptId)}`

export function conceptKindLabel(kind: string | null, draft = false): string {
  if (kind === "AggregateRoot") return draft ? "Candidate aggregate root" : "Aggregate root"
  if (kind === "ValueObject") return "Value object"
  return kind ?? "Unclassified"
}
