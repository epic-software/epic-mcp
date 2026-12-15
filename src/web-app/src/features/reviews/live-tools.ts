import { flag, list, nullable, number, optional, shape, text } from "@epic/web-ui/payload"
import type { ToolBridge } from "@epic/web-ui/tools"
import { workspaceToolClient } from "../../lib/workspace-tool-client.ts"

const pin = shape({ key: text, source: text, revision: text, title: text, text })
const intent = shape({ question: text, checks: list(text), files: list(text), context: list(pin) })
const manifest = shape({
  scanId: text, parentId: optional(nullable(text)), repository: text, branch: text, head: text,
  digest: text, model: text, agents: number, publicKey: text,
})
const finding = shape({
  workspaceId: text, owner: text, scanId: text, findingId: text, repository: text, branch: text, head: text,
  digest: text, title: text, impact: text, location: text, investigator: text, verifier: text, verifiedAt: text, proofHash: text,
})
const observation = shape({
  responseId: text, model: text, started: text, finished: text, verdict: text, title: text, impact: text,
  file: text, line: number, evidence: text, control: text,
})
const account = shape({ workspaceId: text, owner: text })
const scan = shape({
  localWorkspace: text, repositoryId: text, account, manifest, intent, queuedAt: text,
  step: shape({ sequence: number, phase: text, completed: number, projectionHash: optional(nullable(text)) }),
  timing: optional(nullable(shape({ running: optional(nullable(text)), verifying: optional(nullable(text)), ended: optional(nullable(text)) }))),
  assignments: list(nullable(observation)),
  verification: optional(nullable(shape({ flagId: text, branch: text, head: text, tree: text, inputHash: text, result: observation }))),
  finding: optional(nullable(finding)), publishedAt: optional(nullable(text)), notice: optional(nullable(text)),
})
const preview = shape({ manifest, intent, fingerprint: text })
const liveResult = shape({
  excerpt: optional(nullable(shape({ firstLine: number, line: number, lines: list(text) }))),
  account, repositories: list(shape({ id: text, name: text })), model: text, available: flag,
  scans: optional(nullable(list(scan))), sources: optional(nullable(list(pin))), preview: optional(nullable(preview)),
  shared: optional(nullable(list(shape({ finding, publishedAt: text })))),
})
export type Scan = ReturnType<typeof scan>
export type Pin = ReturnType<typeof pin>
export type LiveState = ReturnType<typeof liveResult>
export type Preview = ReturnType<typeof preview>
export const liveParsers = { reviews_live_read: liveResult, reviews_live_apply: liveResult }

export function liveTools(bridge: ToolBridge, workspaceId: string) {
  const { scoped } = workspaceToolClient(bridge, liveParsers, workspaceId)
  return (action: "read" | "excerpt" | "shared" | "sources" | "preview" | "queue" | "stop" | "publish", args: Record<string, unknown> = {}, signal?: AbortSignal) => {
    const input = { request: { ...args, action } }
    return action === "queue" || action === "stop" || action === "publish"
      ? scoped("reviews_live_apply", input, signal)
      : scoped("reviews_live_read", input, signal)
  }
}
