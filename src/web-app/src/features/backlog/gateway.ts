import type { BacklogGateway } from "@epic/web-features/backlog/gateway"
import { backlogCatalog, backlogParsers as parsers, backlogStorage, readReview, type PlanReceipt } from "@epic/web-features/backlog/payloads"
import { GatewayError } from "@epic/web-features/errors"
import type { Parser } from "@epic/web-ui/payload"
import { createToolClient, type ToolBridge } from "../../tools/tool-client.ts"

export type { View } from "@epic/web-features/backlog/payloads"

/** The tool that serves each operation, with the shared parser of its answer. */
export const backlogParsers = {
  backlog_catalog: parsers.catalog,
  backlog_read: parsers.read,
  backlog_requirement_save: parsers.saveRequirement,
  backlog_change: parsers.change,
  backlog_decide: parsers.decide,
}

/** Backlog over the tools of the Epic server. The tool client gives every failure its kind and its write outcome. */
export function mcpBacklogGateway(bridge: ToolBridge): BacklogGateway {
  const client = createToolClient(bridge)
  async function call<K extends keyof typeof backlogParsers>(name: K, args: Record<string, unknown>, signal?: AbortSignal) {
    type Result = ReturnType<typeof backlogParsers[K]>
    const result = await client.call(name, { ...args, storage: backlogStorage }, backlogParsers[name] as Parser<Result>, { signal })
    if (result.storage !== backlogStorage) throw new GatewayError("invalid-response", "Backlog returned a different storage.")
    return result
  }
  // The tools name a workspace and its plans by the IDs of the host, so a receipt must repeat the ones that were sent, and its operation.
  function confirmed(data: PlanReceipt, workspaceId: string, backlogId: string, operationId: string) {
    if (data.workspaceId !== workspaceId || data.backlogId !== backlogId || data.operationId !== operationId) {
      throw new GatewayError("invalid-response", "The planning edit was not confirmed.")
    }
    return data
  }

  return {
    // backlog_requirement_save uses the operation ID only to correlate its reply, so a repeat of a saved edit conflicts.
    idempotentRequirementSave: false,
    catalog: async ({ signal } = {}) => backlogCatalog(await call("backlog_catalog", {}, signal)),
    // The original plan of a workspace has the ID of that workspace.
    async read({ workspaceId, backlogId = workspaceId }, { signal: caller } = {}) {
      // All pages share one deadline, including an independent reread after an uncertain wording edit.
      const deadline = AbortSignal.timeout(100_000)
      const signal = caller ? AbortSignal.any([caller, deadline]) : deadline
      const result = await readReview(async cursor => {
        signal.throwIfAborted()
        const args = cursor ? { workspaceId, backlogId, cursor } : { workspaceId, backlogId }
        const { data } = await call("backlog_read", args, signal)
        if (data.workspaceId !== workspaceId || !data.version) throw new GatewayError("invalid-response", "Backlog returned a different workspace or no version.")
        if (data.backlogId !== backlogId) throw new GatewayError("invalid-response", "Epic returned a different backlog.")
        return data
      })
      signal.throwIfAborted()
      return result
    },
    async change({ workspaceId, change }, { signal } = {}) {
      const { data } = await call("backlog_change", { workspaceId, change }, signal)
      // A new plan takes the ID of the operation that created it.
      return confirmed(data, workspaceId, "createBacklog" in change ? change.operationId : change.backlogId, change.operationId)
    },
    async decide({ workspaceId, decision }, { signal } = {}) {
      const { data } = await call("backlog_decide", { workspaceId, decision }, signal)
      return confirmed(data, workspaceId, decision.backlogId, decision.operationId)
    },
    async saveRequirement({ workspaceId, requirement }, { signal } = {}) {
      const { data } = await call("backlog_requirement_save", { workspaceId, requirement }, signal)
      if (data.workspaceId !== workspaceId || data.operationId !== requirement.operationId || data.submittedId !== requirement.id)
        throw new GatewayError("invalid-response", "The requirement save was not confirmed.")
      return data
    },
  }
}
