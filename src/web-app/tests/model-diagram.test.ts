import assert from "node:assert/strict"
import { test } from "node:test"

import { describeConceptStructure } from "../src/modules/domain-driven-design/domain/concept-structure.ts"
import { createModelDiagram, selectModelConcepts } from "../src/modules/domain-driven-design/viewmodels/model-diagram.ts"
import type { Concept, ConceptRelationship } from "../src/modules/domain-driven-design/domain/model.ts"

function modelFixture() {
  const concept = (id: string, name: string, kind: Concept["kind"]): Concept =>
    ({ id, name, kind, contextId: "CTX-PR-REVIEW", definition: name, notes: "", reviewStatus: "Draft" })
  const concepts = [concept("CON-FINDING", "Finding", "AggregateRoot"), concept("CON-FINDING-ID", "FindingId", "ValueObject"),
    concept("CON-CONTENT-REVISION", "ConcernContentRevision", "Entity"), concept("CON-SHARED", "SharedValue", "ValueObject"),
    concept("CON-REPOSITORY", "Repository", "AggregateRoot")]
  const relationships: ConceptRelationship[] = [
    { contextId: "CTX-PR-REVIEW", sourceId: "CON-FINDING", targetId: "CON-FINDING-ID", kind: "Contains", role: "Identity" },
    { contextId: "CTX-PR-REVIEW", sourceId: "CON-FINDING", targetId: "CON-CONTENT-REVISION", kind: "References", role: "InitialContentRevisionId" },
    { contextId: "CTX-PR-REVIEW", sourceId: "CON-FINDING", targetId: "CON-CONTENT-REVISION", kind: "References", role: "CurrentContentRevisionId" },
    { contextId: "CTX-PR-REVIEW", sourceId: "CON-CONTENT-REVISION", targetId: "CON-SHARED", kind: "Contains", role: "Value" },
  ]
  return { concepts, relationships }
}

test("model diagram deduplicates shared connections, preserves relationship kinds and excludes unrelated definitions", () => {
  const model = modelFixture()
  const finding = model.concepts.find((concept) => concept.id === "CON-FINDING")!
  const structure = describeConceptStructure(finding.id, model.concepts, model.relationships)
  const concepts = [finding, ...structure.map((item) => item.concept)]
  const diagram = createModelDiagram(concepts, model.relationships)
  assert.equal(diagram.nodes.length, new Set(concepts.map((concept) => concept.id)).size)
  const source = diagram.nodes.find((node) => node.concept.id === finding.id)!
  const revision = diagram.nodes.find((node) => node.concept.id === "CON-CONTENT-REVISION")!
  const identity = diagram.nodes.find((node) => node.concept.id === "CON-FINDING-ID")!
  assert.match(diagram.source, /^classDiagram\n/)
  assert.ok(diagram.source.includes(`class ${source.id}["Finding"]`))
  assert.ok(diagram.source.includes("<<AggregateRoot>>"))
  assert.equal(diagram.source.split(`${source.id} --> ${revision.id}`).length - 1, 1)
  assert.ok(diagram.source.includes(`${source.id} *-- ${identity.id}`))
  assert.ok(!diagram.nodes.some((node) => node.concept.id === "CON-REPOSITORY"))
  assert.ok(diagram.source.includes("InitialContentRevisionId : ConcernContentRevision"))
  assert.ok(diagram.source.includes("CurrentContentRevisionId : ConcernContentRevision"))
  assert.deepEqual(createModelDiagram([...concepts].reverse(), model.relationships), diagram)
  const scoped = createModelDiagram(concepts, model.relationships.map((edge) => ({ ...edge, contextId: "OTHER" })))
  assert.equal(scoped.edgeCount, 0)
})

test("UML model encodes authored labels and types without introducing methods or extra classes", () => {
  const model = modelFixture()
  const concept = { ...model.concepts[0], name: 'Unsafe"]\nclick N0 "javascript:alert(1)" <script>`&' }
  const field = ({ id: "field", contextId: concept.contextId, conceptId: concept.id, name: 'Amount\n}\nclass Injected', dataType: 'decimal(12,2) <script>`&', required: false, notes: "Private constraint." })
  const diagram = createModelDiagram([concept], [], [field])
  assert.ok(!diagram.source.includes("<script>"))
  assert.ok(!diagram.source.includes('Unsafe"]'))
  assert.match(diagram.source, /#34;#93;/)
  assert.ok(!diagram.source.includes("decimal("))
  assert.ok(diagram.source.includes("decimal#40;12#44;2#41;"))
  assert.ok(!diagram.source.includes("Private constraint."))
  assert.ok(!diagram.source.includes("\nclass Injected"))
})

test("UML classes show scoped typed fields and relationship roles with a compact view that retains links", () => {
  const model = modelFixture()
  const field = ({ id: "field", contextId: "CTX-PR-REVIEW", conceptId: "CON-FINDING", name: "CreatedAt", dataType: "timestamp", required: true, notes: "A private constraint." })
  const foreign = { ...field, id: "OTHER", contextId: "OTHER", name: "WrongScope" }
  const diagram = createModelDiagram(model.concepts, model.relationships, [field, foreign])
  assert.ok(diagram.source.includes("CreatedAt : timestamp"))
  assert.ok(diagram.source.includes("Identity : FindingId"))
  assert.ok(!diagram.source.includes("WrongScope"))
  assert.ok(!diagram.source.includes("A private constraint."))
  const compact = createModelDiagram(model.concepts, model.relationships, [field], false)
  assert.ok(!compact.source.includes("CreatedAt"))
  assert.ok(!compact.source.includes("InitialContentRevisionId"))
  assert.equal(compact.edgeCount, diagram.edgeCount)
  assert.deepEqual(compact.nodes, diagram.nodes)
  assert.ok(compact.source.includes("<<AggregateRoot>>"))
})

test("focused Finding model always includes its aggregate root and direct types before expanding dependencies", () => {
  const model = modelFixture()
  const focused = selectModelConcepts(model.concepts, model.relationships, "CON-FINDING", false)
  assert.deepEqual(focused.map((concept) => concept.name), ["Finding", "FindingId", "ConcernContentRevision"])
  assert.equal(focused.find((concept) => concept.id === "CON-FINDING")!.kind, "AggregateRoot")
  assert.deepEqual(createModelDiagram(focused, model.relationships).nodes.map(node => node.concept.id).sort(),
    focused.map(concept => concept.id).sort())
  assert.equal(selectModelConcepts(model.concepts, model.relationships, "CON-FINDING", true).length, model.concepts.length)
  assert.equal(selectModelConcepts([], [], undefined, false).length, 0)
})
