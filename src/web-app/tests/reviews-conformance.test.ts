import assert from "node:assert/strict"
import { test } from "node:test"
import { reviewConformance, type ConformanceCall, type ConformanceFailure, type ConformanceServer,
  type ConformanceTarget } from "@epic/web-features/reviews/conformance"
import type { ReviewGateway } from "@epic/web-features/reviews/gateway"
import { mcpReviewGateway } from "../src/features/reviews/findings-gateway.ts"
import type { ToolBridge, ToolResult } from "../src/tools/tool-client.ts"

const operations: Record<string, ConformanceCall["operation"]> = { shared: "findings", detail: "finding", excerpt: "excerpt" }
/** What the tool answers beside every read. */
const surroundings = { account: { workspaceId: "host-workspace", owner: "somebody" }, repositories: [], model: "review-model", available: true }

/** The answer of the tool for an envelope of the gateway. One without the agreed shape stays as it is. */
function answered(operation: ConformanceCall["operation"], envelope: unknown): unknown {
  if (typeof envelope !== "object" || envelope === null || !Object.keys(envelope).length) return envelope
  const { items, next, ...excerpt } = envelope as { items?: unknown; next?: string | null }
  // The server leaves an empty continuation out.
  if (operation === "findings") return { ...surroundings, shared: items, ...next && { next } }
  return { ...surroundings, ...operation === "finding" ? { detail: envelope } : excerpt }
}

/** The failure as the Epic server, the MCP host or the connection produces it. */
function failed({ kind, message, code, writeOutcome }: ConformanceFailure): ToolResult {
  if (kind === "transport") throw new TypeError(message)
  if (kind === "host-refused") throw Object.assign(new Error("MCP error -32000: " + message), { code: -32000 })
  return { isError: true, content: [{ type: "text", text: message }], _meta: { "epic/failure": { code, writeOutcome } } }
}

const bridge = (server: ConformanceServer): ToolBridge => ({
  async callServerTool({ name, arguments: sent }, options) {
    assert.equal(name, "reviews_live_read")
    const { workspaceId, request } = sent as { workspaceId: string; request: Partial<ConformanceCall["place"]> & { action: string } }
    const { action, cursor = null, scanId = null, findingId = null, before = null, digest = null } = request
    const operation = operations[action]
    const answer = await server({ operation, signal: options?.signal, place: { workspaceId, cursor, scanId, findingId, before, digest } })
    return "failure" in answer ? failed(answer.failure)
      : { content: [], structuredContent: answered(operation, answer.envelope) as ToolResult["structuredContent"] }
  },
})

const mcp: ConformanceTarget = { connect: server => mcpReviewGateway(bridge(server)), hosted: true }
for (const { name, run } of reviewConformance(mcp)) test("the MCP adapter of Reviews conforms: " + name, run)

const names = (target: ConformanceTarget) => reviewConformance(target).map(({ name }) => name)
async function failures(target: ConformanceTarget) {
  const failed: string[] = []
  for (const { name, run } of reviewConformance(target)) await run().catch(() => failed.push(name))
  return failed
}

/** The MCP adapter with some members changed on the way to the caller. */
const adapted = (change: (gateway: ReviewGateway) => Partial<ReviewGateway>): ConformanceTarget => ({ ...mcp, connect(server) {
  const gateway = mcp.connect(server)
  return { ...gateway, ...change(gateway) }
} })
const codeless = adapted(() => ({ excerpt: undefined }))

test("the conformance options of Reviews default to every case", () => {
  assert.equal(new Set(names(mcp)).size, names(mcp).length)
  assert.deepEqual(names({ ...mcp, wording: true, excerpt: true }), names(mcp))
  assert.deepEqual([mcp, { ...codeless, excerpt: false }, { ...codeless, excerpt: false, hosted: false, wording: false }].map(target => names(target).length), [30, 23, 21])
})

test("a Reviews adapter without a checkout leaves the excerpt out, and the option is a claim that the suite checks", async () => {
  assert.deepEqual(await failures({ ...codeless, excerpt: false, hosted: false, wording: false }), [])
  assert.deepEqual(await failures({ ...mcp, excerpt: false }), ["the gateway leaves out excerpts"])
  assert.ok((await failures(codeless)).includes("excerpt returns the value of its envelope"))
})

test("a Reviews adapter that loses a cursor, starts again or drops a repeated row fails", async () => {
  const forgetful = adapted(gateway => ({ findings: ({ workspaceId }, options) => gateway.findings({ workspaceId }, options) }))
  assert.deepEqual(await failures(forgetful), ["findings passes the cursor on unchanged and answers the last page",
    "findings reports the refusal of a malformed cursor and does not start again", "findings reports the refusal of the cursor of another workspace and does not start again"])
  const restarting = adapted(gateway => ({ findings: (request, options) => gateway.findings(request, options).catch((failure: unknown) => {
    if (!request.cursor) throw failure
    return gateway.findings({ workspaceId: request.workspaceId }, options)
  }) }))
  assert.deepEqual(await failures(restarting), ["findings reports the refusal of a malformed cursor and does not start again",
    "findings reports the refusal of the cursor of another workspace and does not start again"])
  const known = new Set<string>()
  const dropping = adapted(gateway => ({ findings: async (request, options) => {
    const page = await gateway.findings(request, options)
    if (!request.cursor) known.clear()
    const items = page.items.filter(({ findingId }) => !known.has(findingId))
    for (const { findingId } of items) known.add(findingId)
    return { ...page, items }
  } }))
  assert.ok((await failures(dropping)).includes("findings answers a row that an earlier page had"))
})
