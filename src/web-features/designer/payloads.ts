import { dictionary, flag, list, nullable, number, oneOf, shape, text, type Parser } from "@epic/web-ui/payload"
import type { Scenario, ScenarioNarrative, ScenarioPlacement } from "./scenario-model.ts"
import { GatewayError } from "../errors.ts"

// The answers of the Designer gateway, with one parser per operation. The types mirror the C# records in
// Epic.Designer.Contracts: a member the server can leave empty is written as null, never left out.

export type WorkspaceList = { workspaces: { id: string; code: string; name: string }[] }
export type ContextDefinition = { id: string; name: string; purpose: string }
export type DomainList = { domains: ContextDefinition[] }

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
  /** When the assessment was recorded. No view shows it yet. */
  recordedAtUtc: string
  earlierRequirementWording: boolean
  earlierStepWording: boolean
}

type RequirementLink = {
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

export type ScenarioList = { scenarios: Scenario[] }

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
  recordedAtUtc: text,
  earlierRequirementWording: flag,
  earlierStepWording: flag,
})

/** Reads a member that the server does not have as the value that stands for nothing. */
const none = <T>(value: T): Parser<T> => () => value

/**
 * The parser of a trace. A server without implementation evidence or without work items has nothing to send for those members.
 * Its adapter says so here, and the trace then has none of them, whatever the answer holds.
 */
export function traceParser({ implementation = true, workItems = true } = {}): Parser<ScenarioTrace> {
  return shape<ScenarioTrace>({
    flows: list(shape<TraceFlow>({ id: text, name: text, parentFlowId: nullable(text), position: nullable(number) })),
    steps: list(shape<TraceStep>({ id: text, processFlowId: text, label: text, position: number })),
    requirements: list(shape<RequirementLink>({
      stepId: text,
      requirement: shape<RequirementLink["requirement"]>({ id: text, description: text }),
      latestUpdates: implementation ? list(implementationUpdate) : none([]),
    })),
    evidenceUnavailable: implementation ? flag : none(false),
    requirementWorkItems: workItems ? dictionary(list(workItemReference)) : none({}),
  })
}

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

/**
 * The parser of the answer envelope of each operation. Every adapter reads its answers with these, so a payload becomes a
 * domain value in one place. An envelope of Designer is the value itself.
 */
export const designerParsers = {
  workspaces: shape<WorkspaceList>({ workspaces: list(shape({ id: text, code: text, name: text })) }),
  domains: shape<DomainList>({ domains: list(shape<ContextDefinition>({ id: text, name: text, purpose: text })) }),
  scenarios: scenarioList,
  flow: flowResult,
  trace: traceParser(),
  implementation: implementationDetail,
  workItemProviders: shape<WorkItemProviders>({
    connections: list(shape<WorkItemProviders["connections"][number]>({ id: text, provider: text, serviceUrl: text })),
  }),
  workItems: shape<WorkItemLinks>({ references: list(workItemReference) }),
  saveScenario: scenario,
  reorderScenarios: scenarioList,
  saveFlow: flowResult,
  linkWorkItem: workItemReference,
  unlinkWorkItem: shape<{ removed: true }>({ removed: oneOf(true) }),
}
export type DesignerOperation = keyof typeof designerParsers

/** An answer about another scenario than the requested one confirms nothing. */
export function confirmedScenario(saved: Scenario, id: string) {
  if (saved.id !== id) throw new GatewayError("invalid-response", "Designer returned a different scenario.")
  return saved
}

/** An answer about another flow than the requested one confirms nothing. */
export function confirmedFlow(result: FlowResult, id: string) {
  if (result.flow.id !== id) throw new GatewayError("invalid-response", "Designer returned a different process flow.")
  return result
}
