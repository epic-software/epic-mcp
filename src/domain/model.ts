export const reviewStatuses = ["Draft", "Approved"] as const
export const conceptKinds = ["AggregateRoot", "Entity", "ValueObject"] as const

export type ReviewStatus = typeof reviewStatuses[number]
export type ConceptKind = typeof conceptKinds[number]

export interface BoundedContextInput {
  name: string
  purpose: string
  scope: string
  exclusions: string
  notes: string
  reviewStatus: ReviewStatus
}

export interface BoundedContext extends BoundedContextInput {
  id: string
}

export interface ConceptInput {
  name: string
  definition: string
  kind: ConceptKind | null
  notes: string
  reviewStatus: ReviewStatus
}

export interface Concept extends ConceptInput {
  id: string
  contextId: string
}

export interface DomainModel {
  boundedContexts: BoundedContext[]
  concepts: Concept[]
  relationships: ConceptRelationship[]
  fields: ConceptField[]
}

export interface ConceptFieldInput {
  name: string
  dataType: string
  required: boolean
  notes: string
}

export interface ConceptField extends ConceptFieldInput {
  id: string
  contextId: string
  conceptId: string
}

export interface ConceptRelationshipInput {
  role: string
  targetId: string
  kind: "Contains" | "References"
}

export interface ConceptRelationship extends ConceptRelationshipInput {
  contextId: string
  sourceId: string
}

export class ValidationError extends Error {}

function record(value: unknown): Record<string, unknown> {
  if (!value || typeof value !== "object" || Array.isArray(value)) {
    throw new ValidationError("A JSON object is required.")
  }
  return value as Record<string, unknown>
}

function text(input: Record<string, unknown>, key: string, required = false): string {
  const value = input[key] ?? ""
  if (typeof value !== "string") throw new ValidationError(`${key} must be text.`)
  const normalized = value.trim()
  if (required && !normalized) throw new ValidationError(`${key} is required.`)
  if (normalized.length > (key === "name" ? 200 : 100_000)) {
    throw new ValidationError(`${key} is too long.`)
  }
  return normalized
}

function status(input: Record<string, unknown>): ReviewStatus {
  if (!reviewStatuses.includes(input.reviewStatus as ReviewStatus)) {
    throw new ValidationError("Review status must be Draft or Approved.")
  }
  return input.reviewStatus as ReviewStatus
}

export function parseBoundedContext(value: unknown): BoundedContextInput {
  const input = record(value)
  return {
    name: text(input, "name", true),
    purpose: text(input, "purpose", true),
    scope: text(input, "scope"),
    exclusions: text(input, "exclusions"),
    notes: text(input, "notes"),
    reviewStatus: status(input),
  }
}

export function parseConcept(value: unknown): ConceptInput {
  const input = record(value)
  if (input.kind !== null && !conceptKinds.includes(input.kind as ConceptKind)) {
    throw new ValidationError("Kind must be null, AggregateRoot, Entity or ValueObject.")
  }
  return {
    name: text(input, "name", true),
    definition: text(input, "definition", true),
    kind: input.kind as ConceptKind | null,
    notes: text(input, "notes"),
    reviewStatus: status(input),
  }
}

export function parseRelationship(value: unknown): ConceptRelationshipInput {
  const input = record(value)
  if (input.kind !== "Contains" && input.kind !== "References") {
    throw new ValidationError("Relationship must be Contains or References.")
  }
  const role = text(input, "role", true)
  if (role.length > 120) throw new ValidationError("Role must be at most 120 characters.")
  return { role, targetId: text(input, "targetId", true), kind: input.kind }
}

export function parseConceptField(value: unknown): ConceptFieldInput {
  const input = record(value)
  const dataType = text(input, "dataType", true)
  if (dataType.length > 120) throw new ValidationError("Data type must be at most 120 characters.")
  if (typeof input.required !== "boolean") throw new ValidationError("Required must be true or false.")
  return { name: text(input, "name", true), dataType, required: input.required, notes: text(input, "notes") }
}
