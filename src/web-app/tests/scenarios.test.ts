import assert from "node:assert/strict"
import { test } from "node:test"

import { calculateReadingProgress, filterScenarios, selectActiveScenario } from "../src/modules/domain-driven-design/lib/scenario-navigation.ts"
import type { ScenarioViewModel } from "../src/modules/domain-driven-design/viewmodels/process-scenarios.ts"

test("scenario search covers business fields and preserves source order", () => {
  const first: ScenarioViewModel = {
    id: "approval", title: "Approve payment", businessPurpose: "Settle invoices",
    startingFacts: { preconditions: ["Evidence available"], assumptions: ["Known account"] },
    interaction: { participant: "Reviewer", trigger: "Payment requested", informationUsed: ["Invoice amount"], actions: ["Confirm approval"] },
    successfulOutcome: ["Payment recorded"], alternativeOutcomes: [{ title: "Rejected", outcome: "Payment withheld", unresolved: "Escalation" }],
    openQuestions: [{ question: "Who delegates?", blocks: "Eligibility" }], sourceSections: "Scope"
  }
  const second = { ...first, id: "reconcile", title: "Reconcile payment" }
  const scenarios = [first, second]
  const ids = (query: string) => filterScenarios(scenarios, query).map(scenario => scenario.id)
  assert.deepEqual(ids("  APPROVAL  "), ["approval", "reconcile"])
  for (const term of ["invoices", "evidence", "known account", "reviewer", "requested", "amount", "recorded", "rejected", "withheld", "escalation", "delegates", "eligibility"])
    assert.deepEqual(ids(term), ["approval", "reconcile"])
  assert.deepEqual(ids("reconcile"), ["reconcile"])
  assert.deepEqual(ids("   "), scenarios.map(scenario => scenario.id))
  assert.deepEqual(ids("unmatched"), [])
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
