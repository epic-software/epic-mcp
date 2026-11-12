import assert from "node:assert/strict"
import { readFileSync } from "node:fs"
import { test } from "node:test"

import { calculateReadingProgress, filterScenarios, selectActiveScenario } from "../src/modules/domain-driven-design/lib/scenario-navigation.ts"
import type { ProcessScenariosViewModel } from "../src/modules/domain-driven-design/viewmodels/process-scenarios.ts"

const model = JSON.parse(readFileSync(new URL("../src/modules/domain-driven-design/data/code-review-scenarios.json", import.meta.url), "utf8")) as ProcessScenariosViewModel

test("scenario search covers business fields and preserves source order", () => {
  const ids = (query: string) => filterScenarios(model.scenarios, query).map((scenario) => scenario.id)
  assert.deepEqual(ids("  ZERO-OBSERVATION  "), ["raise-flag"])
  assert.deepEqual(ids("evidence applicability"), ["identify-review-subject"])
  assert.deepEqual(ids("eligibility, delegation and automation"), ["accept-flag"])
  assert.deepEqual(ids("concurrent-decision"), ["accept-flag"])
  assert.deepEqual(ids("discount"), [])
  assert.deepEqual(ids("accept-flag"), ["accept-flag"])
  assert.deepEqual(ids("delegate"), ["accept-flag", "dismiss-flag"])
  assert.deepEqual(ids("   "), model.scenarios.map((scenario) => scenario.id))
  assert.deepEqual(ids("unmatched business term"), [])
  assert.equal(model.scenarios.length, 4)
})

test("process progress follows section boundaries and handles the last or empty result", () => {
  const positions = [{ id: "subject", top: -400 }, { id: "flag", top: 96 }, { id: "decision", top: 800 }]
  assert.equal(selectActiveScenario(positions, 95), "subject")
  assert.equal(selectActiveScenario(positions, 96), "flag")
  assert.equal(selectActiveScenario(positions, 800), "decision")
  assert.equal(selectActiveScenario([{ id: "subject", top: 600 }], 96), "subject")
  assert.equal(selectActiveScenario(positions, 96, true), "decision")
  assert.equal(selectActiveScenario([], 96), undefined)
  assert.equal(selectActiveScenario([], 96, true), undefined)
})

test("scenario content preserves identities and unresolved review consequences without examples", () => {
  assert.deepEqual(model.scenarios.map((scenario) => scenario.id), ["identify-review-subject", "raise-flag", "accept-flag", "dismiss-flag"])
  const acceptance = model.scenarios.find((scenario) => scenario.id === "accept-flag")!
  const dismissal = model.scenarios.find((scenario) => scenario.id === "dismiss-flag")!
  assert.match(acceptance.successfulOutcome.join(" "), /closes the Flag/)
  assert.match(acceptance.successfulOutcome.join(" "), /results in a Finding/)
  assert.ok(dismissal.openQuestions.some((question) => /effect of dismissal on Flag closure/.test(question.question) && /lifecycle/.test(question.blocks)))
  assert.match(dismissal.successfulOutcome.join(" "), /alternative Flag-review outcome/)
  for (const scenario of model.scenarios) {
    assert.ok(scenario.openQuestions.every((question) => question.question.trim() && question.blocks.trim()))
    assert.equal("examples" in scenario, false)
    assert.doesNotMatch(JSON.stringify(scenario), /\b(?:examples?|typical case|counterexample)\b/i)
  }
})

test("reading progress is bounded and follows the visible scenario range", () => {
  const positions = [{ top: 100, bottom: 500 }, { top: 600, bottom: 1000 }]
  assert.equal(calculateReadingProgress(positions, 100), 0)
  assert.equal(calculateReadingProgress(positions, 550), 50)
  assert.equal(calculateReadingProgress(positions, 1000), 100)
  assert.equal(calculateReadingProgress(positions, 1200), 100)
  assert.equal(calculateReadingProgress(positions, -50), 0)
  assert.equal(calculateReadingProgress(positions, 550, true), 100)
  assert.equal(calculateReadingProgress([], 100, true), 0)
  assert.equal(calculateReadingProgress([{ top: 100, bottom: 100 }], 100), 0)
})
