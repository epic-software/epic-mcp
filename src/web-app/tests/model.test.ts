import assert from "node:assert/strict"
import { test } from "node:test"
import { modelFixture } from "./model-fixture.ts"


test("seed preserves context evidence and imports the draft Finding structure with shared references", () => {
  const model = modelFixture()
  assert.equal(model.boundedContexts.length, 1)
  const context = model.boundedContexts[0]
  assert.equal(context.id, "CTX-PR-REVIEW")
  assert.equal(context.name, "Review & resolution process")
  assert.equal(context.reviewStatus, "Draft")
  for (let question = 1; question <= 5; question++) assert.match(context.notes, new RegExp(`Q-CTX-0${question}`))
  assert.match(context.notes, /Business approval: not recorded/)
  assert.match(context.notes, /not available at their referenced paths/)
  assert.equal(model.concepts.length, 31)
  assert.ok(model.concepts.every((concept) => concept.contextId === context.id && concept.reviewStatus === "Draft"))
  assert.deepEqual(model.concepts.filter((concept) => concept.kind === "AggregateRoot").map((concept) => concept.name), ["Finding", "Flag"])
  assert.equal(model.concepts.filter((concept) => concept.kind === "Entity").length, 3)
  assert.equal(model.concepts.filter((concept) => concept.kind === "ValueObject").length, 15)
  assert.equal(model.relationships.length, 24)
  assert.match(model.concepts.find((concept) => concept.name === "Finding")!.notes, /InitialContentRevisionId retains the accepted basis/)
  assert.match(model.concepts.find((concept) => concept.name === "Flag")!.notes, /newer recommendation explicitly describes terminal Dismissed/)
})
