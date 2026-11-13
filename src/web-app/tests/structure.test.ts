import assert from "node:assert/strict"
import { test } from "node:test"
import { describeConceptStructure } from "../src/modules/domain-driven-design/domain/concept-structure.ts"
import type { Concept, ConceptRelationship } from "../src/modules/domain-driven-design/domain/model.ts"

test("structure follows owned and referenced types but stops at another aggregate and excludes foreign contexts", () => {
  const concept = (id: string, kind: Concept["kind"], contextId = "payments"): Concept =>
    ({ id, name: id, kind, contextId, definition: id, notes: "", reviewStatus: "Draft" })
  const concepts = [concept("Payment", "AggregateRoot"), concept("Line", "Entity"), concept("Amount", "ValueObject"),
    concept("Rate", "ValueObject"), concept("Invoice", "AggregateRoot"), concept("InvoiceLine", "Entity"),
    concept("Foreign", "Entity", "other")]
  const link = (sourceId: string, targetId: string, kind: ConceptRelationship["kind"], role = targetId): ConceptRelationship =>
    ({ contextId: "payments", sourceId, targetId, kind, role })
  const links = [link("Payment", "Line", "Contains"), link("Line", "Amount", "Contains"),
    link("Payment", "Rate", "References", "CurrentRate"), link("Payment", "Rate", "References", "PriorRate"),
    link("Rate", "Amount", "References"), link("Payment", "Invoice", "References"),
    link("Invoice", "InvoiceLine", "Contains"), link("Line", "Payment", "References"),
    link("Payment", "Foreign", "References")]
  const structure = describeConceptStructure("Payment", concepts, links)
  assert.deepEqual(structure.filter(item => item.membership === "Owned").map(item => item.concept.id).sort(), ["Amount", "Line"])
  assert.deepEqual(structure.filter(item => item.membership === "Referenced").map(item => item.concept.id).sort(), ["Invoice", "Rate"])
  assert.deepEqual(structure.find(item => item.concept.id === "Rate")!.paths.sort(), ["CurrentRate", "PriorRate"])
  assert.deepEqual(describeConceptStructure("missing", concepts, links), [])
})
