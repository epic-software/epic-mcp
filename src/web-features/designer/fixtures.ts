import domains from "./fixtures/domains.json" with { type: "json" }
import flow from "./fixtures/flow.json" with { type: "json" }
import implementation from "./fixtures/implementation.json" with { type: "json" }
import linkWorkItem from "./fixtures/link-work-item.json" with { type: "json" }
import reorderScenarios from "./fixtures/reorder-scenarios.json" with { type: "json" }
import saveFlow from "./fixtures/save-flow.json" with { type: "json" }
import saveScenario from "./fixtures/save-scenario.json" with { type: "json" }
import scenarios from "./fixtures/scenarios.json" with { type: "json" }
import trace from "./fixtures/trace.json" with { type: "json" }
import unlinkWorkItem from "./fixtures/unlink-work-item.json" with { type: "json" }
import workItemProviders from "./fixtures/work-item-providers.json" with { type: "json" }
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
