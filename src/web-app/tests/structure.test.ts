import assert from "node:assert/strict"
import { test } from "node:test"
import { describeConceptStructure } from "../src/modules/domain-driven-design/domain/concept-structure.ts"
import { modelFixture } from "./model-fixture.ts"

const findingId = "CON-FINDING"

test("Finding structure separates owned identity, origin and Notes from shared revision evidence and other roots", () => {
  const model = modelFixture()
  const items = describeConceptStructure(findingId, model.concepts, model.relationships)
  assert.deepEqual(items.slice(0, 2).map((item) => item.membership), ["Owned", "Owned"])
  assert.deepEqual(items.filter((item) => item.membership === "Owned").map((item) => item.concept.name), ["FindingId", "FindingOrigin", "Note"])
  assert.deepEqual(items.filter((item) => item.concept.kind === "Entity").map((item) => item.concept.name), ["Note", "ConcernContentRevision", "VerificationObservation"])
  assert.equal(items.filter((item) => item.concept.kind === "ValueObject").length, 15)
  assert.equal(items.find((item) => item.concept.name === "Reporter")!.membership, "Referenced")
  assert.equal(items.find((item) => item.concept.name === "ConcernContentRevision")!.paths.length, 2)
  assert.ok(items.find((item) => item.concept.name === "LineRange")!.paths.some((path) => path.includes("SourcePin")))
  assert.deepEqual(items.filter((item) => item.concept.kind === "AggregateRoot").map((item) => item.concept.name), ["Flag"])
  assert.ok(model.relationships.filter((edge) => edge.targetId === "CON-CONTENT-REVISION").every((edge) => edge.kind === "References"))
  assert.match(model.concepts.find((concept) => concept.id === "CON-REPORTER")!.notes, /not inferred from RaisedBy/)
  assert.match(model.concepts.find((concept) => concept.id === "CON-SOURCE-PIN")!.notes, /without a fabricated file path/)
  assert.match(model.concepts.find((concept) => concept.id === "CON-REPRODUCTION-REPORT")!.notes, /null run inventory means provenance is unavailable/)
  assert.match(model.concepts.find((concept) => concept.id === "CON-CONTENT-REVISION")!.notes, /null-versus-empty distinctions/)
})
