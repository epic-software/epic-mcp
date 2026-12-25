import { GatewayError } from "@epic/web-features/errors"
import type { ReviewGateway } from "@epic/web-features/reviews/gateway"
import type { ToolBridge } from "../../tools/tool-client.ts"
import { liveTools, type LiveState } from "./live-tools.ts"

const sameId = (left: string, right: string) => left.toLowerCase() === right.toLowerCase()

/**
 * The approved findings over the tools of the Epic server. Every answer names the account that this PC uses on its host. A page or a
 * record of another account than the one of the first page belongs to another list, so it is refused with the member `account`.
 */
export function mcpReviewGateway(app: ToolBridge): ReviewGateway {
  let account: LiveState["account"] | undefined

  function checkAccount(current: LiveState["account"]) {
    if (account && (account.owner !== current.owner || account.workspaceId !== current.workspaceId))
      throw new GatewayError("rejected", "The connected account changed. Refresh workspace findings.", { member: "account" })
  }
  const invalid = (message: string) => new GatewayError("invalid-response", message)

  return {
    async findings({ workspaceId, cursor }, { signal } = {}) {
      const result = await liveTools(app, workspaceId)("shared", cursor == null ? {} : { cursor }, signal)
      if (cursor == null) account = result.account
      else checkAccount(result.account)
      if (!result.shared) throw invalid("Epic returned no findings. Try reading them again.")
      return { items: result.shared, next: result.next ?? null }
    },
    async finding({ workspaceId, scanId, findingId, before }, { signal } = {}) {
      const { account: current, detail } = await liveTools(app, workspaceId)("detail", { scanId, findingId, before: before ?? undefined }, signal)
      checkAccount(current)
      if (!detail) throw invalid("This finding is no longer available.")
      if (!sameId(detail.finding.scanId, scanId) || !sameId(detail.finding.findingId, findingId))
        throw invalid("Epic returned a different finding. Try opening it again.")
      return { ...detail, before: detail.before ?? null, own: detail.finding.owner === current.owner || undefined }
    },
    async excerpt({ workspaceId, scanId, findingId, digest }, { signal } = {}) {
      const { excerpt } = await liveTools(app, workspaceId)("excerpt", { scanId, findingId, digest }, signal)
      return { excerpt: excerpt ?? null }
    },
  }
}
