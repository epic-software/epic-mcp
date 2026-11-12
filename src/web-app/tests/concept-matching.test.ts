import assert from "node:assert/strict"
import { test } from "node:test"

import type { Concept } from "../src/modules/domain-driven-design/domain/model.ts"
import { createConceptMatcher } from "../src/modules/domain-driven-design/lib/concept-matching.ts"

function concept(name: string, contextId = "review"): Concept {
  return { id: `${contextId}:${name}`, contextId, name, definition: `${name} in ${contextId}.`, kind: null, notes: "", reviewStatus: "Draft" }
}

test("concept matching preserves text, handles case and plurals, and respects Unicode word boundaries", () => {
  const match = createConceptMatcher([concept("Flag"), concept("Repository"), concept("Pull Request")])
  const text = "FLAG, flags and Flag's Repository. Repositories and pull requests. Flagpole, flagged, préFlag, Flagé, Flag_id, 2Flag."
  const segments = match(text)
  assert.equal(segments.map((segment) => segment.text).join(""), text)
  assert.deepEqual(segments.filter((segment) => segment.concept).map((segment) => segment.text), ["FLAG", "flags", "Flag", "Repository", "Repositories", "pull requests"])
  assert.deepEqual(match("Flag").filter((segment) => segment.concept).map((segment) => segment.text), ["Flag"])
})

test("concept matching prefers complete phrases and escapes regular expression punctuation", () => {
  const match = createConceptMatcher([concept("Flag"), concept("Flag review decision"), concept("C++"), concept("A(B)")])
  const text = "The Flag review decision concerns a Flag, C++ and A(B)."
  assert.deepEqual(match(text).filter((segment) => segment.concept).map((segment) => segment.concept?.name), ["Flag review decision", "Flag", "C++", "A(B)"])
  const exact = createConceptMatcher([concept("Flag"), concept("Flags")])
  assert.equal(exact("Flags")[0].concept?.name, "Flags")
})

test("concept matchers use the supplied context definitions and refresh when saved definitions change", () => {
  const review = concept("Finding", "review")
  const audit = concept("Finding", "audit")
  assert.equal(createConceptMatcher([review])("Finding")[0].concept?.definition, "Finding in review.")
  assert.equal(createConceptMatcher([audit])("Finding")[0].concept?.definition, "Finding in audit.")
  assert.equal(createConceptMatcher([{ ...review, definition: "The saved definition." }])("Finding")[0].concept?.definition, "The saved definition.")
})

test("missing and unknown concepts remain plain text", () => {
  assert.deepEqual(createConceptMatcher([])("No concepts yet."), [{ text: "No concepts yet." }])
  assert.deepEqual(createConceptMatcher([{ ...concept("Flag"), definition: " " }])("Flag"), [{ text: "Flag" }])
  assert.deepEqual(createConceptMatcher([concept("Flag")])("<b>Unknown</b>"), [{ text: "<b>Unknown</b>" }])
})
