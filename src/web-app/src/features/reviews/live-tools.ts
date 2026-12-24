import { flag, list, nullable, number, optional, shape, text } from "@epic/web-ui/payload"
import type { ToolBridge } from "../../tools/tool-client.ts"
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
const cases = shape({ trigger: text, actual: text, controlCase: text, controlActual: text })
const claim = shape({ trigger: text, expected: text, observed: text, controlCase: text, controlExpected: text, falsifier: text })
const observation = shape({
  responseId: text, model: text, started: text, finished: text, verdict: text, title: text, impact: text,
  file: text, line: number, evidence: text, control: text, claim: optional(nullable(claim)), check: optional(nullable(cases)),
})
const request = shape({ id: text, revision: text, resolution: flag, started: text, actor: text, model: text,
  branch: text, head: text, tree: text, inputHash: text })
const proof = shape({ flagId: text, branch: text, head: text, tree: text, inputHash: text, result: observation,
  measured: optional(nullable(cases)), policy: optional(text), provider: optional(text), intentDigest: optional(text) })
const update = shape({ finding, flagId: text, revision: text, version: number, state: text, head: text,
  branch: text, model: text, level: text, checkedAt: text, checkHash: text, verdict: text })
const receipt = shape({ version: number, flagId: text, revision: text, state: text, head: text, branch: text, model: text,
  level: text, checkedAt: text, checkHash: text, verdict: text, at: text, author: optional(nullable(text)) })
const summary = shape({ scanId: text, findingId: text, title: text, location: text, state: text, publishedAt: text,
  updatedAt: text, author: optional(nullable(text)) })
const track = shape({ flagId: text, index: number, revision: text, state: text, pending: optional(nullable(request)),
  finding: optional(nullable(finding)), publishedAt: optional(nullable(text)), approvalDigest: optional(nullable(text)),
  preview: optional(nullable(update)), sharedVersion: number, sharedThrough: number,
  history: list(shape({ request, at: text, state: text, outcome: text, proof: optional(nullable(proof)), reason: optional(nullable(text)) })) })
const account = shape({ workspaceId: text, owner: text })
const scan = shape({
  localWorkspace: text, repositoryId: text, account, manifest, intent, queuedAt: text,
  step: shape({ sequence: number, phase: text, completed: number, projectionHash: optional(nullable(text)) }),
  timing: optional(nullable(shape({ running: optional(nullable(text)), verifying: optional(nullable(text)), ended: optional(nullable(text)) }))),
  assignments: list(nullable(observation)),
  verification: optional(nullable(proof)), tracks: optional(nullable(list(track))),
  finding: optional(nullable(finding)), publishedAt: optional(nullable(text)), notice: optional(nullable(text)),
})
const preview = shape({ manifest, intent, fingerprint: text })
const liveResult = shape({
  target: optional(nullable(shape({ branch: text, head: text }))),
  excerpt: optional(nullable(shape({ firstLine: number, line: number, lines: list(text) }))),
  account, repositories: list(shape({ id: text, name: text })), model: text, available: flag,
  scans: optional(nullable(list(scan))), sources: optional(nullable(list(pin))), preview: optional(nullable(preview)),
  shared: optional(nullable(list(summary))), next: optional(nullable(text)),
  detail: optional(nullable(shape({ finding, publishedAt: text, history: list(receipt), before: optional(nullable(number)) }))),
})
export type Track = ReturnType<typeof track>
export type Receipt = ReturnType<typeof receipt>
export type Scan = ReturnType<typeof scan>
export type Pin = ReturnType<typeof pin>
export type LiveState = ReturnType<typeof liveResult>
export type Preview = ReturnType<typeof preview>
export const liveParsers = { reviews_live_read: liveResult, reviews_live_apply: liveResult }

export function liveTools(bridge: ToolBridge, workspaceId: string) {
  const { scoped } = workspaceToolClient(bridge, liveParsers, workspaceId)
  return (action: "read" | "excerpt" | "shared" | "detail" | "sources" | "preview" | "queue" | "stop" | "publish" |
    "verify" | "resolve" | "cancelCheck" | "decide" | "share" | "target", args: Record<string, unknown> = {}, signal?: AbortSignal) => {
    const input = { request: { ...args, action } }
    return ["queue", "stop", "publish", "verify", "resolve", "cancelCheck", "decide", "share"].includes(action)
      ? scoped("reviews_live_apply", input, signal)
      : scoped("reviews_live_read", input, signal)
  }
}
