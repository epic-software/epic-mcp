import { randomUUID } from "node:crypto"
import { mkdirSync, readFileSync } from "node:fs"
import { homedir } from "node:os"
import { dirname, isAbsolute, join, resolve } from "node:path"
import { DatabaseSync } from "node:sqlite"

import {
  parseBoundedContext,
  parseConcept,
  parseRelationship,
  parseConceptField,
  type BoundedContext,
  type Concept,
  type ConceptField,
  type ConceptRelationship,
  type DomainModel,
  ValidationError,
} from "../src/domain/model.ts"
import { validateRelationship } from "../src/domain/concept-structure.ts"

export class NotFoundError extends Error {}
export class ConflictError extends Error {}

const contextColumns = "id, name, purpose, scope, exclusions, notes, review_status AS reviewStatus"
const conceptColumns = "id, context_id AS contextId, name, definition, kind, notes, review_status AS reviewStatus"
const relationshipColumns = "context_id AS contextId, source_id AS sourceId, role, target_id AS targetId, kind"
const fieldColumns = "id, context_id AS contextId, concept_id AS conceptId, name, data_type AS dataType, required, notes"

function epicDatabasePath() {
  const configured = process.env.EPIC_DATABASE
  if (configured?.trim()) {
    if (!isAbsolute(configured)) throw new Error("Use an absolute Epic database path.")
    return configured
  }
  const localData = process.platform === "win32"
    ? process.env.LOCALAPPDATA ?? join(homedir(), "AppData", "Local")
    : process.env.XDG_DATA_HOME ?? join(homedir(), ".local", "share")
  return join(localData, "Epic", "epic.db")
}

export class ModelStore {
  readonly database: DatabaseSync

  constructor(path = epicDatabasePath()) {
    if (path !== ":memory:") mkdirSync(dirname(resolve(path)), { recursive: true })
    this.database = new DatabaseSync(path)
    this.database.exec("PRAGMA foreign_keys = ON; PRAGMA busy_timeout = 5000;")
    const version = this.database.prepare("PRAGMA user_version").get()!.user_version
    if (version === 0 || version === 1) {
      try {
        this.transaction(() => {
          const currentVersion = this.database.prepare("PRAGMA user_version").get()!.user_version
          const schema = readFileSync(new URL("./schema.sql", import.meta.url), "utf8")
          if (currentVersion === 0) {
            this.database.exec(schema)
            const seed = JSON.parse(readFileSync(new URL("./seed.json", import.meta.url), "utf8")) as DomainModel
            for (const context of seed.boundedContexts) this.saveContext(context, context.id, true)
            for (const concept of seed.concepts) this.saveConcept(concept.contextId, concept, concept.id, true)
          } else if (currentVersion === 1) {
            // Reuse the canonical table definition while retaining every existing model record.
            this.database.exec("ALTER TABLE concept RENAME TO previous_concept")
            this.database.exec(schema.slice(schema.indexOf("CREATE TABLE concept (")))
            this.database.exec(`INSERT INTO concept (id, context_id, name, definition, kind, notes, review_status)
              SELECT id, context_id, name, definition, CASE kind WHEN 'Aggregate' THEN 'AggregateRoot' ELSE kind END, notes, review_status FROM previous_concept;
              DROP TABLE previous_concept;`)
          } else if (currentVersion === 2 || currentVersion === 3) return
          this.importFindingDefinitions()
          this.database.exec("PRAGMA user_version = 2")
        })
      } catch (error) {
        this.database.close()
        throw error
      }
    } else if (version !== 2 && version !== 3) {
      this.database.close()
      throw new Error(`Unsupported database version: ${version}`)
    }
    if (version !== 3) {
      try {
        this.transaction(() => {
          const schema = readFileSync(new URL("./schema.sql", import.meta.url), "utf8")
          if (!this.database.prepare("SELECT 1 FROM sqlite_master WHERE type = 'table' AND name = 'concept_field'").get()) {
            this.database.exec(schema.slice(schema.indexOf("CREATE TABLE concept_field (")))
          }
          this.database.exec("PRAGMA user_version = 3")
        })
      } catch (error) { this.database.close(); throw error }
    }
  }

  readModel(): DomainModel {
    return {
      boundedContexts: this.database.prepare(`SELECT ${contextColumns} FROM bounded_context ORDER BY name COLLATE NOCASE`).all() as unknown as BoundedContext[],
      concepts: this.database.prepare(`SELECT ${conceptColumns} FROM concept ORDER BY name COLLATE NOCASE`).all() as unknown as Concept[],
      relationships: this.database.prepare(`SELECT ${relationshipColumns} FROM concept_relationship ORDER BY source_id, role`).all() as unknown as ConceptRelationship[],
      fields: this.database.prepare(`SELECT ${fieldColumns} FROM concept_field ORDER BY name COLLATE NOCASE`).all().map((field) => ({ ...field, required: Boolean(field.required) })) as unknown as ConceptField[],
    }
  }

  getContext(id: string): BoundedContext {
    const context = this.database.prepare(`SELECT ${contextColumns} FROM bounded_context WHERE id = ?`).get(id)
    if (!context) throw new NotFoundError("Bounded context not found.")
    return context as unknown as BoundedContext
  }

  getConcept(contextId: string, id: string): Concept {
    this.getContext(contextId)
    const concept = this.database.prepare(`SELECT ${conceptColumns} FROM concept WHERE context_id = ? AND id = ?`).get(contextId, id)
    if (!concept) throw new NotFoundError("Concept not found in this bounded context.")
    return concept as unknown as Concept
  }

  saveContext(value: unknown, id = `CTX-${randomUUID()}`, create = false): BoundedContext {
    const input = parseBoundedContext(value)
    const values = [input.name, input.purpose, input.scope, input.exclusions, input.notes, input.reviewStatus, id]
    if (create) {
      this.database.prepare("INSERT INTO bounded_context (name, purpose, scope, exclusions, notes, review_status, id) VALUES (?, ?, ?, ?, ?, ?, ?)").run(...values)
    } else {
      this.getContext(id)
      this.database.prepare("UPDATE bounded_context SET name = ?, purpose = ?, scope = ?, exclusions = ?, notes = ?, review_status = ? WHERE id = ?").run(...values)
    }
    return this.getContext(id)
  }

  saveConcept(contextId: string, value: unknown, id = `CON-${randomUUID()}`, create = false): Concept {
    return this.transaction(() => this.writeConcept(contextId, value, id, create))
  }

  private writeConcept(contextId: string, value: unknown, id: string, create: boolean): Concept {
    this.getContext(contextId)
    const input = parseConcept(value)
    const values = [input.name, input.definition, input.kind, input.notes, input.reviewStatus, id, contextId]
    if (!create) {
      const previous = this.getConcept(contextId, id)
      const model = this.readModel()
      if (previous.kind === "AggregateRoot" && input.kind !== previous.kind && model.relationships.some((edge) => edge.sourceId === id && edge.kind === "Contains")) {
        throw new ValidationError("Reassign owned members before changing an aggregate root classification.")
      }
      const concepts = model.concepts.map((concept) => concept.id === id ? { ...concept, ...input } : concept)
      for (const edge of model.relationships.filter((edge) => edge.sourceId === id || edge.targetId === id)) validateRelationship(edge, concepts, model.relationships)
    }
    try {
      if (create) {
        this.database.prepare("INSERT INTO concept (name, definition, kind, notes, review_status, id, context_id) VALUES (?, ?, ?, ?, ?, ?, ?)").run(...values)
      } else {
        this.database.prepare("UPDATE concept SET name = ?, definition = ?, kind = ?, notes = ?, review_status = ? WHERE id = ? AND context_id = ?").run(...values)
      }
    } catch (error) {
      if (error instanceof Error && error.message.includes("UNIQUE constraint failed: concept.context_id, concept.name")) {
        throw new ConflictError("A concept with this name already exists in this bounded context.")
      }
      throw error
    }
    return this.getConcept(contextId, id)
  }

  saveRelationship(contextId: string, sourceId: string, value: unknown): ConceptRelationship {
    return this.transaction(() => {
      this.getConcept(contextId, sourceId)
      const input = parseRelationship(value)
      this.getConcept(contextId, input.targetId)
      const edge = { contextId, sourceId, ...input }
      const model = this.readModel()
      validateRelationship(edge, model.concepts, model.relationships)
      this.database.prepare(`INSERT INTO concept_relationship (context_id, source_id, role, target_id, kind) VALUES (?, ?, ?, ?, ?)
        ON CONFLICT (context_id, source_id, role) DO UPDATE SET target_id = excluded.target_id, kind = excluded.kind`).run(contextId, sourceId, input.role, input.targetId, input.kind)
      return edge
    })
  }

  removeRelationship(contextId: string, sourceId: string, role: string) {
    this.getConcept(contextId, sourceId)
    const result = this.database.prepare("DELETE FROM concept_relationship WHERE context_id = ? AND source_id = ? AND role = ?").run(contextId, sourceId, role)
    if (result.changes === 0) throw new NotFoundError("Relationship not found.")
  }

  saveField(contextId: string, conceptId: string, value: unknown, id = `FIELD-${randomUUID()}`, create = false): ConceptField {
    this.getConcept(contextId, conceptId)
    const input = parseConceptField(value)
    if (!create && !this.database.prepare("SELECT 1 FROM concept_field WHERE context_id = ? AND concept_id = ? AND id = ?").get(contextId, conceptId, id)) {
      throw new NotFoundError("Field not found in this definition.")
    }
    try {
      const values = [input.name, input.dataType, Number(input.required), input.notes, id, contextId, conceptId]
      if (create) this.database.prepare("INSERT INTO concept_field (name, data_type, required, notes, id, context_id, concept_id) VALUES (?, ?, ?, ?, ?, ?, ?)").run(...values)
      else this.database.prepare("UPDATE concept_field SET name = ?, data_type = ?, required = ?, notes = ? WHERE id = ? AND context_id = ? AND concept_id = ?").run(...values)
    } catch (error) {
      if (error instanceof Error && error.message.includes("UNIQUE constraint failed: concept_field.context_id")) throw new ConflictError("A field with this name already exists in this definition.")
      throw error
    }
    return { id, contextId, conceptId, ...input }
  }

  removeField(contextId: string, conceptId: string, id: string) {
    this.getConcept(contextId, conceptId)
    if (!this.database.prepare("DELETE FROM concept_field WHERE context_id = ? AND concept_id = ? AND id = ?").run(contextId, conceptId, id).changes) {
      throw new NotFoundError("Field not found in this definition.")
    }
  }

  createMember(contextId: string, sourceId: string, value: unknown): Concept {
    return this.transaction(() => {
      this.getConcept(contextId, sourceId)
      if (!value || typeof value !== "object" || Array.isArray(value)) throw new ValidationError("Member input must be an object.")
      const input = value as { concept: unknown; role: unknown }
      if (this.database.prepare("SELECT 1 FROM concept_relationship WHERE context_id = ? AND source_id = ? AND role = ?").get(contextId, sourceId, typeof input.role === "string" ? input.role.trim() : "")) {
        throw new ConflictError("This role is already linked. Edit the existing relationship instead.")
      }
      const concept = this.saveConcept(contextId, input.concept, undefined, true)
      this.saveRelationship(contextId, sourceId, { role: input.role, kind: "Contains", targetId: concept.id })
      return concept
    })
  }

  private importFindingDefinitions() {
    const source = JSON.parse(readFileSync(new URL("./finding-model.json", import.meta.url), "utf8")) as Pick<DomainModel, "concepts" | "relationships">
    for (const concept of source.concepts) {
      if (!this.database.prepare("SELECT 1 FROM bounded_context WHERE id = ?").get(concept.contextId)) continue
      const exists = this.database.prepare("SELECT 1 FROM concept WHERE id = ?").get(concept.id)
      this.saveConcept(concept.contextId, concept, concept.id, !exists)
    }
    for (const edge of source.relationships) {
      if (this.database.prepare("SELECT 1 FROM bounded_context WHERE id = ?").get(edge.contextId)) this.saveRelationship(edge.contextId, edge.sourceId, edge)
    }
  }

  private transaction<T>(work: () => T): T {
    if (this.database.isTransaction) return work()
    this.database.exec("BEGIN IMMEDIATE")
    try {
      const result = work()
      this.database.exec("COMMIT")
      return result
    } catch (error) {
      this.database.exec("ROLLBACK")
      throw error
    }
  }

  close() {
    this.database.close()
  }
}
