import excerpt from "./fixtures/excerpt.json" with { type: "json" }
import findingFirst from "./fixtures/finding-first.json" with { type: "json" }
import finding from "./fixtures/finding.json" with { type: "json" }
import findingsLast from "./fixtures/findings-last.json" with { type: "json" }
import findings from "./fixtures/findings.json" with { type: "json" }
import type { ReviewOperation } from "./payloads.ts"

/**
 * The answer of each operation, in the form of the gateway. The finding is the one of the signed wire fixture, and a contract test
 * holds the Epic server to all of them. Parse a value before use. The files are also exported by name, for a reader without JavaScript.
 */
export const reviewFixtures: Readonly<Record<ReviewOperation, unknown>> = { findings, finding, excerpt }

/** The page after the one in `reviewFixtures`, and the last one. It repeats a finding of that page. */
export const lastFindingsFixture: unknown = findingsLast

/** The history before the one in `reviewFixtures`, with the first entry. */
export const firstHistoryFixture: unknown = findingFirst
