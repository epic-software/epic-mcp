import { dictionary, flag, list, nullable, number, oneOf, optional, shape, text, type Parser } from "@epic/web-ui/payload"
import type { Scenario, ScenarioNarrative, ScenarioPlacement } from "./scenario-model.ts"
import { GatewayError } from "../errors.ts"

// The answers of the Designer gateway, with one parser per operation. The types mirror the C# records in
// Epic.Designer.Contracts: a member the server can leave empty is written as null. Only a member that is optional here is left out:
// a fact that a host recorded, which a server that reads the provider does not have, and a mark that there is more.

export type WorkspaceList = { workspaces: { id: string; code: string; name: string }[] }
export type ContextDefinition = { id: string; name: string; purpose: string }
export type DomainList = { domains: ContextDefinition[] }

export type ProcessStep = { id: string; label: string; description: string; position: number }
export type FlowResult = {
  flow: { id: string; name: string; parentFlowId: string | null; position: number | null; structureVersion: number }
  steps: (ProcessStep & { retiredAtUtc: string | null })[]
  directChildPositions: number[]
}

/** The labels of a repository, as they were when the assessment was recorded or as its provider gives them now. */
export type GitSource = {
  provider: string
  providerOrganization: string
  repositoryLocator: string
  repositoryName: string
  /** The base address of the provider. This member and the two below are there only for a source that is read as it was recorded. */
  serviceUrl?: string
  recordedAtUtc?: string
  recordedBy?: string
}

export type ImplementationUpdate = {
  id: string
  source: GitSource
  baseline: { refName: string; scannedHeadCommit: string; scannedAtUtc: string }
  assessment: "Implemented" | "Partial" | "NoImplementationFound"
  summary: string
  gaps: string | null
  recordedAtUtc: string
  recordedBy: string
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
/** Where and when a work item was recorded. Its title and address are those of that moment. */
export type RecordedWorkItem = {
  provider: string
  /** The base address of the provider, from a server that sends it. The view does not need it: the item has an address of its own. */
  serviceUrl?: string
  recordedAtUtc: string
  recordedBy?: string
}
export type WorkItemReference = {
  referenceId: string
  /** Null when the server cannot read the item. */
  item: WorkItem | null
  /**
   * There when the item is shown as it was recorded, and left out when it was read at the provider. The view says of an item
   * without it that it is a recorded one when the gateway reaches no provider.
   */
  recorded?: RecordedWorkItem
  /** Only in the answer to a link: what it changed for other links of the same item. */
  note?: string
}
export type WorkItemLinks = { references: WorkItemReference[] }
export type WorkItemProviders = { connections: { id: string; provider: string; serviceUrl: string }[] }

export type ScenarioTrace = {
  flows: TraceFlow[]
  steps: TraceStep[]
  requirements: RequirementLink[]
  evidenceUnavailable: boolean
  requirementWorkItems: Record<string, WorkItemReference[]>
  /** The adapter could not read the work items of the requirements, so `requirementWorkItems` is empty. Left out when it read them. */
  workItemsUnavailable?: boolean
  /** The server has more updates than it sent. Left out when these are all. */
  moreEvidence?: boolean
  /** The server has more links to work items than it sent. Left out when these are all. */
  moreWorkItems?: boolean
}

export type ImplementationDetail = {
  locations: {
    relativePath: string
    archiveEntryPath: string | null
    startLine: number
    endLine: number
    lastChangedCommit: string
    explanation: string
    /**
     * The exact text of the lines, which can be empty. Null when the server does not keep it: it was left out, or removed later.
     * With `excerptsWithheld` it is null because this reader does not get it.
     */
    excerpt: string | null
  }[]
  /** True when the server keeps source texts and does not give them to this reader. */
  excerptsWithheld?: boolean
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
  recorded: optional(shape<RecordedWorkItem>({ provider: text, serviceUrl: optional(text), recordedAtUtc: text, recordedBy: optional(text) })),
  note: optional(text),
})

const implementationUpdate = shape<ImplementationUpdate>({
  id: text,
  source: shape<GitSource>({
    provider: text, providerOrganization: text, repositoryLocator: text, repositoryName: text,
    serviceUrl: optional(text), recordedAtUtc: optional(text), recordedBy: optional(text),
  }),
  baseline: shape<ImplementationUpdate["baseline"]>({ refName: text, scannedHeadCommit: text, scannedAtUtc: text }),
  assessment: oneOf("Implemented", "Partial", "NoImplementationFound"),
  summary: text,
  gaps: nullable(text),
  recordedAtUtc: text,
  recordedBy: text,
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
    workItemsUnavailable: workItems ? optional(flag) : none(undefined),
    moreEvidence: implementation ? optional(flag) : none(undefined),
    moreWorkItems: workItems ? optional(flag) : none(undefined),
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
    excerpt: nullable(text),
  })),
  excerptsWithheld: optional(flag),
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

/** An answer that lacks a scenario of the new order confirms nothing. It can hold other scenarios, and a later order than this one. */
export function confirmedOrder(result: ScenarioList, order: readonly { id: string }[]) {
  const saved = new Set(result.scenarios.map(({ id }) => id))
  if (!order.every(({ id }) => saved.has(id))) throw new GatewayError("invalid-response", "Designer returned the order of different scenarios.")
  return result
}

/** An answer about another flow than the requested one confirms nothing. */
export function confirmedFlow(result: FlowResult, id: string) {
  if (result.flow.id !== id) throw new GatewayError("invalid-response", "Designer returned a different process flow.")
  return result
}
