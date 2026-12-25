import type { CallOptions } from "../gateway.ts"
import type { DomainList, FlowResult, ImplementationDetail, ProcessStep, ScenarioList, ScenarioTrace, WorkItemLinks, WorkItemProviders, WorkItemReference,
  WorkspaceList } from "./payloads.ts"
import type { Scenario, ScenarioNarrative, ScenarioScope } from "./scenario-model.ts"

/** What every write carries. */
export interface DesignerWrite {
  /**
   * Names one edit. The view makes it and sends it again with an identical repeat of an edit whose outcome is unknown.
   * An adapter whose server takes no operation ID leaves it out.
   */
  operationId: string
}

export type ScenarioAddress = ScenarioScope & { scenarioId: string }

export interface SaveScenarioRequest extends ScenarioScope, DesignerWrite {
  id: string
  title: string
  narrative: ScenarioNarrative
  /** The version that the edit was made on. Null creates the scenario. */
  expectedVersion: number | null
  /** The ID for a process flow that the save creates and links. */
  newProcessFlowId?: string
}

export interface ReorderScenariosRequest extends ScenarioScope, DesignerWrite {
  section: string
  /** Every scenario of the section in its new order, each with the version that the reader saw. */
  order: { id: string; expectedVersion: number }[]
}

export interface SaveFlowRequest extends ScenarioScope, DesignerWrite {
  id: string
  name: string
  parentFlowId: string | null
  position: number | null
  /** The `structureVersion` of the flow that the edit was made on. */
  expectedVersion: number
  steps: ProcessStep[]
}

export type LinkWorkItemRequest = ScenarioAddress & DesignerWrite & { providerConnectionId: string; locator: string }
export type UnlinkWorkItemRequest = ScenarioAddress & DesignerWrite & { referenceId: string }

/**
 * The work items of other systems that a scenario refers to. A server that reaches no provider has `list` and `unlink` alone: it
 * answers what was recorded with a link, and the view then offers no new one.
 */
export interface DesignerWorkItems {
  /** The connections that a link can use. Absent: the server reaches no provider. */
  providers?(request: { workspaceId: string }, options?: CallOptions): Promise<WorkItemProviders>
  list(request: ScenarioAddress, options?: CallOptions): Promise<WorkItemLinks>
  /** Resolves the item at its provider and links it. It needs `providers`. */
  link?(request: LinkWorkItemRequest, options?: CallOptions): Promise<WorkItemReference>
  unlink(request: UnlinkWorkItemRequest, options?: CallOptions): Promise<{ removed: true }>
}

/**
 * The operations of Designer, without a word about how they travel. Each shell has an adapter.
 * An adapter parses every answer with the shared parsers, checks that it belongs to the request, and rejects with a
 * `GatewayError`. A write is sent once: the caller decides about a retry.
 * An optional member that is absent says that the server has no such feature. The view then shows in the place of that part
 * what the shell states about it with the host capability `unavailable`.
 */
export interface DesignerGateway {
  /**
   * Whether the server keeps the operation ID of a write, and so answers an identical repeat from its record. The view then locks an
   * edit whose outcome is unknown and offers the same request again. The record in such an answer can be newer than the write.
   * Without it the edit stays open, because a repeat of a saved edit conflicts with the version that the edit made.
   */
  readonly idempotentWrites?: boolean
  /** The workspaces to choose from. The view never asks: this is for a shell that does not know them. */
  workspaces?(options?: CallOptions): Promise<WorkspaceList>
  domains(request: { workspaceId: string }, options?: CallOptions): Promise<DomainList>
  scenarios(request: ScenarioScope, options?: CallOptions): Promise<ScenarioList>
  /** The flow with its direct steps. A step that was retired has the time of it. */
  flow(request: ScenarioScope & { flowId: string }, options?: CallOptions): Promise<FlowResult>
  /** The flows and the steps of a scenario with their requirements. Without `implementation` it has no updates, and without `workItems` no items. */
  trace(request: ScenarioAddress, options?: CallOptions): Promise<ScenarioTrace>
  /** The code behind one implementation update. Absent: the server keeps no implementation evidence. */
  implementation?(request: { workspaceId: string; updateId: string }, options?: CallOptions): Promise<ImplementationDetail>
  /** Absent: the server keeps no links to work items. */
  readonly workItems?: DesignerWorkItems
  /** Answers with the saved scenario. */
  saveScenario(request: SaveScenarioRequest, options?: CallOptions): Promise<Scenario>
  /** Answers with the scenarios of the section. */
  reorderScenarios(request: ReorderScenariosRequest, options?: CallOptions): Promise<ScenarioList>
  /** Saves the direct steps and answers with the saved flow. */
  saveFlow(request: SaveFlowRequest, options?: CallOptions): Promise<FlowResult>
}
