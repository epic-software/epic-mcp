import { GatewayError } from "../errors.ts"
import type { BacklogGateway } from "./gateway.ts"
import { refused, type Mutation, type RequirementEdit, type View } from "./payloads.ts"

// Reads whether the workspace has the wording of this edit. Another version than the edited one shows that somebody saved since.
async function wordingSaved(gateway: BacklogGateway, workspaceId: string, backlogId: string, edit: RequirementEdit) {
  let current: View
  try {
    current = await gateway.read({ workspaceId, backlogId })
  } catch (failure) {
    throw new GatewayError("invalid-response", "The saved wording could not be checked. Check it again before retrying.", { cause: failure })
  }
  const row = current.requirements.find(r => r.id === edit.id)
  if (row?.description === edit.description && row.descriptionVersion) return true
  if (row?.descriptionVersion !== edit.expectedVersion) {
    throw new GatewayError("invalid-response", "The requirement changed. Close and refresh before editing it again.")
  }
  return false
}

/**
 * Sends one edit of the planning views and returns once its receipt confirms that very edit. A lost reply to a wording
 * edit is settled by reading the wording back, over any transport, before the edit is offered again.
 *
 * A `retry` repeats an edit whose first attempt ended unknown. The refusal of a repeat is true of that request only, because the
 * first attempt may be in the plan. It therefore rejects with the outcome `Unknown`: only a receipt, or the wording that is read
 * back, settles the edit. So an outcome that `refused` accepts always means that nothing of this edit was saved.
 */
export async function saveMutation(gateway: BacklogGateway, workspaceId: string, edit: Mutation, retry = false) {
  try {
    await send(gateway, workspaceId, edit, retry)
  } catch (failure) {
    if (!retry || !(failure instanceof GatewayError) || !refused(failure)) throw failure
    throw new GatewayError("rejected", "This attempt was not accepted, but an earlier one may have been saved. " + failure.message,
      { cause: failure, code: failure.code, writeOutcome: "Unknown", member: failure.member })
  }
}

async function send(gateway: BacklogGateway, workspaceId: string, edit: Mutation, retry: boolean) {
  const { backlogId, operationId, expectedVersion } = edit
  if ("requirement" in edit) {
    const wording = edit.requirement
    // Only a server that keeps the operation ID can repeat a saved edit. Any other would refuse its old wording version.
    // A new requirement has no version, and every server reuses one that has exactly the same wording.
    if (retry && wording.expectedVersion && !gateway.idempotentRequirementSave && await wordingSaved(gateway, workspaceId, backlogId, wording)) return
    try {
      const receipt = await gateway.saveRequirement({ workspaceId, requirement: { ...wording, operationId } })
      const saved = receipt.requirement
      if (receipt.operationId !== operationId || receipt.submittedId !== wording.id ||
        !saved.id || saved.description !== wording.description || !saved.descriptionVersion) {
        throw new GatewayError("invalid-response", "The requirement save was not confirmed.")
      }
    } catch (failure) {
      if (!wording.expectedVersion || (refused(failure) && !retry)) throw failure
      const saved = wordingSaved(gateway, workspaceId, backlogId, wording)
      // The refusal of a repeat says more than a wording that cannot settle the first attempt.
      if (!await (refused(failure) ? saved.catch(() => false) : saved)) throw failure
    }
    return
  }
  const receipt = "decision" in edit
    ? await gateway.decide({ workspaceId, decision: { ...edit.decision, backlogId, operationId, expectedVersion } })
    : await gateway.change({ workspaceId, change: edit })
  if (receipt.operationId !== operationId || receipt.revision < 1) {
    throw new GatewayError("invalid-response", "The planning edit was not confirmed.")
  }
}
