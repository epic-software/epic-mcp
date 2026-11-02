import type { BoundedContext, BoundedContextInput, Concept, ConceptInput, ConceptRelationship, ConceptRelationshipInput, ConceptField, ConceptFieldInput, DomainModel } from "@/domain/model"

async function request<T>(path: string, options?: RequestInit): Promise<T> {
  const response = await fetch(path, options)
  const result = await response.json()
  if (!response.ok) throw new Error(result.error ?? "Unable to complete the request.")
  return result as T
}

export function readModel(signal?: AbortSignal) {
  return request<DomainModel>("/api/model", { signal })
}

export function saveBoundedContext(input: BoundedContextInput, id?: string) {
  return request<BoundedContext>(`/api/bounded-contexts${id ? `/${encodeURIComponent(id)}` : ""}`, {
    method: id ? "PUT" : "POST",
    headers: { "Content-Type": "application/json" },
    body: JSON.stringify(input),
  })
}

export function saveConcept(contextId: string, input: ConceptInput, id?: string) {
  return request<Concept>(`/api/bounded-contexts/${encodeURIComponent(contextId)}/concepts${id ? `/${encodeURIComponent(id)}` : ""}`, {
    method: id ? "PUT" : "POST",
    headers: { "Content-Type": "application/json" },
    body: JSON.stringify(input),
  })
}

function relationshipPath(contextId: string, sourceId: string) {
  return `/api/bounded-contexts/${encodeURIComponent(contextId)}/concepts/${encodeURIComponent(sourceId)}`
}

export function createMember(contextId: string, sourceId: string, concept: ConceptInput, role: string) {
  return request<{ concept: Concept; relationships: ConceptRelationship[] }>(`${relationshipPath(contextId, sourceId)}/members`, {
    method: "POST", headers: { "Content-Type": "application/json" }, body: JSON.stringify({ concept, role }),
  })
}

export function saveRelationship(contextId: string, sourceId: string, input: ConceptRelationshipInput) {
  return request<ConceptRelationship>(`${relationshipPath(contextId, sourceId)}/relationships/${encodeURIComponent(input.role)}`, {
    method: "PUT", headers: { "Content-Type": "application/json" }, body: JSON.stringify(input),
  })
}

export async function removeRelationship(contextId: string, sourceId: string, role: string) {
  await request(`${relationshipPath(contextId, sourceId)}/relationships/${encodeURIComponent(role)}`, { method: "DELETE" })
}

export function saveField(contextId: string, conceptId: string, input: ConceptFieldInput, id?: string) {
  return request<ConceptField>(`${relationshipPath(contextId, conceptId)}/fields${id ? `/${encodeURIComponent(id)}` : ""}`, {
    method: id ? "PUT" : "POST", headers: { "Content-Type": "application/json" }, body: JSON.stringify(input),
  })
}

export async function removeField(contextId: string, conceptId: string, id: string) {
  await request(`${relationshipPath(contextId, conceptId)}/fields/${encodeURIComponent(id)}`, { method: "DELETE" })
}
