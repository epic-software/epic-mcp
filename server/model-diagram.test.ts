import assert from "node:assert/strict"
import { test } from "node:test"

import { describeConceptStructure } from "../src/domain/concept-structure.ts"
import { createModelDiagram, selectModelConcepts } from "../src/viewmodels/model-diagram.ts"
import { ModelStore } from "./store.ts"

test("model diagram deduplicates shared connections, preserves relationship kinds and excludes unrelated definitions", (t) => {
  const store = new ModelStore(":memory:")
  t.after(() => store.close())
  const model = store.readModel()
  const finding = model.concepts.find((concept) => concept.id === "CON-FINDING")!
  const structure = describeConceptStructure(finding.id, model.concepts, model.relationships)
  const concepts = [finding, ...structure.map((item) => item.concept)]
  const diagram = createModelDiagram(concepts, model.relationships)
  assert.equal(diagram.nodes.length, new Set(concepts.map((concept) => concept.id)).size)
  const source = diagram.nodes.find((node) => node.concept.id === finding.id)!
  const revision = diagram.nodes.find((node) => node.concept.id === "CON-CONTENT-REVISION")!
  const identity = diagram.nodes.find((node) => node.concept.id === "CON-FINDING-ID")!
  assert.ok(diagram.source.startsWith("classDiagram\ndirection LR\n"))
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

test("UML model encodes authored labels and types without introducing methods or extra classes", (t) => {
  const store = new ModelStore(":memory:")
  t.after(() => store.close())
  const model = store.readModel()
  const concept = { ...model.concepts[0], name: 'Unsafe"]\nclick N0 "javascript:alert(1)" <script>`&' }
  const field = store.saveField(concept.contextId, concept.id, { name: 'Amount\n}\nclass Injected', dataType: 'decimal(12,2) <script>`&', required: false, notes: "Private constraint." }, undefined, true)
  const diagram = createModelDiagram([concept], [], [field])
  assert.equal(diagram.source.split("\n").length, 9)
  assert.ok(!diagram.source.includes("<script>"))
  assert.ok(!diagram.source.includes('Unsafe"]'))
  assert.match(diagram.source, /#34;#93;/)
  assert.ok(!diagram.source.includes("decimal("))
  assert.ok(diagram.source.includes("decimal#40;12#44;2#41;"))
  assert.ok(!diagram.source.includes("Private constraint."))
  assert.ok(!diagram.source.includes("\nclass Injected"))
})

test("UML classes show scoped typed fields and relationship roles with a compact view that retains links", (t) => {
  const store = new ModelStore(":memory:")
  t.after(() => store.close())
  const model = store.readModel()
  const field = store.saveField("CTX-PR-REVIEW", "CON-FINDING", { name: "CreatedAt", dataType: "timestamp", required: true, notes: "A private constraint." }, undefined, true)
  const foreign = { ...field, id: "OTHER", contextId: "OTHER", name: "WrongScope" }
  const diagram = createModelDiagram(model.concepts, model.relationships, [field, foreign])
  assert.ok(diagram.source.includes("CreatedAt : timestamp"))
  assert.ok(diagram.source.includes("FindingId : FindingId"))
  assert.ok(!diagram.source.includes("WrongScope"))
  assert.ok(!diagram.source.includes("A private constraint."))
  const compact = createModelDiagram(model.concepts, model.relationships, [field], false)
  assert.ok(!compact.source.includes("CreatedAt"))
  assert.ok(!compact.source.includes("InitialContentRevisionId"))
  assert.equal(compact.edgeCount, diagram.edgeCount)
  assert.deepEqual(compact.nodes, diagram.nodes)
  assert.ok(compact.source.includes("<<AggregateRoot>>"))
})

test("focused Finding model always includes its aggregate root and direct types before expanding dependencies", (t) => {
  const store = new ModelStore(":memory:")
  t.after(() => store.close())
  const model = store.readModel()
  const focused = selectModelConcepts(model.concepts, model.relationships, "CON-FINDING", false)
  assert.deepEqual(focused.map((concept) => concept.name), ["ConcernContentRevision", "Finding", "FindingId", "FindingOrigin", "Remark"])
  assert.equal(focused.find((concept) => concept.id === "CON-FINDING")!.kind, "AggregateRoot")
  assert.equal(createModelDiagram(focused, model.relationships).edgeCount, 4)
  assert.equal(selectModelConcepts(model.concepts, model.relationships, "CON-FINDING", true).length, model.concepts.length)
  assert.equal(selectModelConcepts([], [], undefined, false).length, 0)
})
