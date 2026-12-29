import type { CallOptions } from "../gateway.ts"
import type { BacklogCatalog, Change, Decision, EditIdentity, PlanReceipt, RequirementEdit, RequirementReceipt, View } from "./payloads.ts"

export interface BacklogReadRequest {
  workspaceId: string
  /** The plan to open. Without it the answer is the plan that the workspace opens with, and names it. */
  backlogId?: string
}

export interface BacklogChangeRequest {
  workspaceId: string
  change: EditIdentity & Change
}

export interface BacklogDecisionRequest {
  workspaceId: string
  decision: EditIdentity & Decision
}

export interface BacklogRequirementRequest {
  workspaceId: string
  requirement: RequirementEdit & { operationId: string }
}

/**
 * The operations of Backlog, without a word about how they travel. Each shell has an adapter.
 * An adapter parses every answer with the shared parsers, checks that it belongs to the request, and rejects with a
 * `GatewayError`. A write is sent once: the caller decides about a retry.
 */
export interface BacklogGateway {
  /**
   * Whether the server keeps the operation ID of a requirement save, and so answers an identical repeat with the first receipt, as
   * every server does for a change and a decision. An uncertain edit of a wording is then sent again before anything is read.
   * Without it the wording is read first, because a repeat of a saved edit would conflict with the version that the edit made.
   */
  readonly idempotentRequirementSave?: boolean
  catalog(options?: CallOptions): Promise<BacklogCatalog>
  /** The complete review: an adapter follows the pages of a large plan itself. */
  read(request: BacklogReadRequest, options?: CallOptions): Promise<View>
  change(request: BacklogChangeRequest, options?: CallOptions): Promise<PlanReceipt>
  decide(request: BacklogDecisionRequest, options?: CallOptions): Promise<PlanReceipt>
  saveRequirement(request: BacklogRequirementRequest, options?: CallOptions): Promise<RequirementReceipt>
}
