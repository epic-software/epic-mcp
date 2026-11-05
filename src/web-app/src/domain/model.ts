export const reviewStatuses = ["Draft", "Approved"] as const
export const conceptKinds = ["AggregateRoot", "Entity", "ValueObject"] as const

export type ReviewStatus = typeof reviewStatuses[number]
export type ConceptKind = typeof conceptKinds[number]

export interface BoundedContextInput {
  expectedVersion?: number
  name: string
  purpose: string
  scope: string
  exclusions: string
  notes: string
  reviewStatus: ReviewStatus
}

export interface BoundedContext extends BoundedContextInput {
  version?: number
  id: string
}

export interface ConceptInput {
  expectedVersion?: number
  name: string
  definition: string
  kind: ConceptKind | null
  notes: string
  reviewStatus: ReviewStatus
}

export interface Concept extends ConceptInput {
  version?: number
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
  expectedVersion?: number
  name: string
  dataType: string
  required: boolean
  notes: string
}

export interface ConceptField extends ConceptFieldInput {
  version?: number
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
