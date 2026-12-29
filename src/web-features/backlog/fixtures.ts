import catalog from "./fixtures/catalog.json" with { type: "json" }
import change from "./fixtures/change.json" with { type: "json" }
import decide from "./fixtures/decide.json" with { type: "json" }
import read from "./fixtures/read.json" with { type: "json" }
import requirementSave from "./fixtures/requirement-save.json" with { type: "json" }
import type { BacklogOperation } from "./payloads.ts"

/**
 * The answer envelope of each operation, as the Epic server returns it. A contract test on the server writes these
 * files and fails when an answer differs. Parse a value before use. The files are also exported by name, for a
 * reader without JavaScript.
 */
export const backlogFixtures: Readonly<Record<BacklogOperation, unknown>> = { catalog, read, change, decide, saveRequirement: requirementSave }
