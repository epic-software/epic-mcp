import domains from "./fixtures/domains.json" with { type: "json" }
import flow from "./fixtures/flow.json" with { type: "json" }
import implementationRecorded from "./fixtures/implementation-recorded.json" with { type: "json" }
import implementation from "./fixtures/implementation.json" with { type: "json" }
import linkWorkItem from "./fixtures/link-work-item.json" with { type: "json" }
import reorderScenarios from "./fixtures/reorder-scenarios.json" with { type: "json" }
import saveFlow from "./fixtures/save-flow.json" with { type: "json" }
import saveScenario from "./fixtures/save-scenario.json" with { type: "json" }
import scenarios from "./fixtures/scenarios.json" with { type: "json" }
import traceRecorded from "./fixtures/trace-recorded.json" with { type: "json" }
import trace from "./fixtures/trace.json" with { type: "json" }
import unlinkWorkItem from "./fixtures/unlink-work-item.json" with { type: "json" }
import workItemProviders from "./fixtures/work-item-providers.json" with { type: "json" }
import workItemsRecorded from "./fixtures/work-items-recorded.json" with { type: "json" }
import workItems from "./fixtures/work-items.json" with { type: "json" }
import workspaces from "./fixtures/workspaces.json" with { type: "json" }
import type { DesignerOperation } from "./payloads.ts"

/**
 * The answer envelope of each operation, as the Epic server returns it. A contract test on the server writes these
 * files and fails when an answer differs. Parse a value before use. The files are also exported by name, for a
 * reader without JavaScript.
 */
export const designerFixtures: Readonly<Record<DesignerOperation, unknown>> = { workspaces, domains, scenarios, flow, trace, implementation,
  workItemProviders, workItems, saveScenario, reorderScenarios, saveFlow, linkWorkItem, unlinkWorkItem }

/**
 * The same reads for records that a host keeps and does not check at a provider: who recorded them and when, and a source text that
 * is left out. They are of another scenario than the envelopes above.
 */
export const designerRecordedFixtures: Readonly<Record<"trace" | "implementation" | "workItems", unknown>> = {
  trace: traceRecorded, implementation: implementationRecorded, workItems: workItemsRecorded }

/** The recorded evidence for a reader who does not get source texts. No server of this repository withholds them, so it is made from the one above. */
export const designerWithheldImplementation: unknown = { ...implementationRecorded, excerptsWithheld: true,
  locations: implementationRecorded.locations.map(location => ({ ...location, excerpt: null })) }
