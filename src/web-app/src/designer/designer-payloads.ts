import { dictionary, flag, list, nullable, number, oneOf, shape, text, type Parser } from "@epic/web-ui/payload"
import type { Scenario, ScenarioNarrative, ScenarioPlacement } from "./scenario-model.ts"

// The Designer tool results the app reads, with one parser per tool. The types mirror the C# records in
// Epic.Designer.Contracts: a member the server can leave empty is written as null, never left out.

export type DesignerWorkspace = { id: string; name: string }
export type ContextDefinition = { id: string; name: string; purpose: string }

export type ProcessStep = { id: string; label: string; description: string; position: number }
export type FlowResult = {
  flow: { id: string; name: string; parentFlowId: string | null; position: number | null; structureVersion: number }
  steps: (ProcessStep & { retiredAtUtc: string | null })[]
  directChildPositions: number[]
}

export type ImplementationUpdate = {
  id: string
  source: { repositoryName: string }
  baseline: { refName: string; scannedHeadCommit: string; scannedAtUtc: string }
  assessment: "Implemented" | "Partial" | "NoImplementationFound"
  summary: string
  gaps: string | null
  earlierRequirementWording: boolean
  earlierStepWording: boolean
}

export type RequirementLink = {
  stepId: string
  requirement: { id: string; description: string }
  latestUpdates: ImplementationUpdate[]
}

export type TraceFlow = { id: string; name: string; parentFlowId: string | null; position: number | null }
export type TraceStep = { id: string; processFlowId: string; label: string; position: number }

export type WorkItem = { displayKey: string; title: string; url: string; organization: string }
export type WorkItemReference = { referenceId: string; item: WorkItem | null }
export type WorkItemLinks = { references: WorkItemReference[] }
export type WorkItemProviders = { connections: { id: string; provider: string; serviceUrl: string }[] }

export type ScenarioTrace = {
  flows: TraceFlow[]
  steps: TraceStep[]
  requirements: RequirementLink[]
  evidenceUnavailable: boolean
  requirementWorkItems: Record<string, WorkItemReference[]>
}

export type ImplementationDetail = {
  locations: {
    relativePath: string
    archiveEntryPath: string | null
    startLine: number
    endLine: number
    lastChangedCommit: string
    explanation: string
    excerpt: string
  }[]
}

type ScenarioList = { scenarios: Scenario[] }

/** What each Designer tool the app calls returns. */
export type DesignerResults = {
  designer_workspace_list: { workspaces: DesignerWorkspace[] }
  designer_domain_list: { domains: ContextDefinition[] }
  designer_scenario_list: ScenarioList
  designer_scenario_reorder: ScenarioList
  designer_scenario_save: Scenario
  designer_flow_read: FlowResult
  designer_flow_save: FlowResult
  designer_scenario_trace: ScenarioTrace
  designer_implementation_update_read: ImplementationDetail
  designer_work_item_provider_list: WorkItemProviders
  designer_scenario_work_item_list: WorkItemLinks
  designer_scenario_work_item_link: WorkItemReference
  designer_scenario_work_item_unlink: { removed: true }
}

// The app also builds a placement and a narrative for a save, so their types leave members optional.
// The server writes every one of them.
const placement = shape<ScenarioPlacement>({
  section: text, group: nullable(text), sectionOrder: number, position: number, isGroupOverview: flag,
})
const narrative = shape<ScenarioNarrative>({
  businessPurpose: text,
  startingFacts: shape<ScenarioNarrative["startingFacts"]>({ preconditions: list(text), assumptions: list(text) }),
  interaction: shape<ScenarioNarrative["interaction"]>({
    participant: text, trigger: text, informationUsed: list(text), actions: list(text),
  }),
  successfulOutcome: list(text),
  alternativeOutcomes: list(shape<ScenarioNarrative["alternativeOutcomes"][number]>({
    title: text, outcome: text, unresolved: nullable(text),
  })),
  openQuestions: list(shape<ScenarioNarrative["openQuestions"][number]>({ question: text, blocks: text })),
  sourceSections: text,
  placement: nullable(placement),
  processDiagram: nullable(text),
})
const scenario = shape<Scenario>({ id: text, title: text, narrative, processFlowId: nullable(text), version: number })
const scenarioList = shape<ScenarioList>({ scenarios: list(scenario) })

const flowResult = shape<FlowResult>({
  flow: shape<FlowResult["flow"]>({
    id: text, name: text, parentFlowId: nullable(text), position: nullable(number), structureVersion: number,
  }),
  steps: list(shape<FlowResult["steps"][number]>({
    id: text, label: text, description: text, position: number, retiredAtUtc: nullable(text),
  })),
  directChildPositions: list(number),
})

const workItemReference = shape<WorkItemReference>({
  referenceId: text,
  item: nullable(shape<WorkItem>({ displayKey: text, title: text, url: text, organization: text })),
})

const implementationUpdate = shape<ImplementationUpdate>({
  id: text,
  source: shape<ImplementationUpdate["source"]>({ repositoryName: text }),
  baseline: shape<ImplementationUpdate["baseline"]>({ refName: text, scannedHeadCommit: text, scannedAtUtc: text }),
  assessment: oneOf("Implemented", "Partial", "NoImplementationFound"),
  summary: text,
  gaps: nullable(text),
  earlierRequirementWording: flag,
  earlierStepWording: flag,
})
const scenarioTrace = shape<ScenarioTrace>({
  flows: list(shape<TraceFlow>({ id: text, name: text, parentFlowId: nullable(text), position: nullable(number) })),
  steps: list(shape<TraceStep>({ id: text, processFlowId: text, label: text, position: number })),
  requirements: list(shape<RequirementLink>({
    stepId: text,
    requirement: shape<RequirementLink["requirement"]>({ id: text, description: text }),
    latestUpdates: list(implementationUpdate),
  })),
  evidenceUnavailable: flag,
  requirementWorkItems: dictionary(list(workItemReference)),
})

const implementationDetail = shape<ImplementationDetail>({
  locations: list(shape<ImplementationDetail["locations"][number]>({
    relativePath: text,
    archiveEntryPath: nullable(text),
    startLine: number,
    endLine: number,
    lastChangedCommit: text,
    explanation: text,
    excerpt: text,
  })),
})

/** One parser per Designer tool. A tool without a parser does not compile, and neither does a call to it. */
export const designerParsers: { [K in keyof DesignerResults]: Parser<DesignerResults[K]> } = {
  designer_workspace_list: shape<DesignerResults["designer_workspace_list"]>({
    workspaces: list(shape<DesignerWorkspace>({ id: text, name: text })),
  }),
  designer_domain_list: shape<DesignerResults["designer_domain_list"]>({
    domains: list(shape<ContextDefinition>({ id: text, name: text, purpose: text })),
  }),
  designer_scenario_list: scenarioList,
  designer_scenario_reorder: scenarioList,
  designer_scenario_save: scenario,
  designer_flow_read: flowResult,
  designer_flow_save: flowResult,
  designer_scenario_trace: scenarioTrace,
  designer_implementation_update_read: implementationDetail,
  designer_work_item_provider_list: shape<WorkItemProviders>({
    connections: list(shape<WorkItemProviders["connections"][number]>({ id: text, provider: text, serviceUrl: text })),
  }),
  designer_scenario_work_item_list: shape<WorkItemLinks>({ references: list(workItemReference) }),
  designer_scenario_work_item_link: workItemReference,
  designer_scenario_work_item_unlink: shape<DesignerResults["designer_scenario_work_item_unlink"]>({ removed: oneOf(true) }),
}
