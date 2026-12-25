import assert from "node:assert/strict"
import { test } from "node:test"
import { GatewayError } from "@epic/web-features/errors"
import { reviewFixtures } from "@epic/web-features/reviews/fixtures"
import type { FindingRecord } from "@epic/web-features/reviews/gateway"
import { createReviewMemory } from "@epic/web-features/reviews/memory"
import { reviewParsers } from "@epic/web-features/reviews/payloads"
import { mcpReviewGateway } from "../src/features/reviews/findings-gateway.ts"
import type { ToolBridge, ToolResult } from "../src/tools/tool-client.ts"

const record = reviewParsers.finding(structuredClone(reviewFixtures.finding), "") as FindingRecord
const { workspaceId, scanId, findingId, proofHash: digest } = record.finding
const address = { workspaceId, scanId, findingId }

/** A server whose account the test can change between two calls. */
function server(account: { workspaceId: string; owner: string }) {
  const answer = { shared: [], next: "more", detail: record, repositories: [], model: "review-model", available: true }
  const bridge: ToolBridge = { callServerTool: async () => ({ content: [], structuredContent: { ...answer, account: { ...account } } as ToolResult["structuredContent"] }) }
  return mcpReviewGateway(bridge)
}

test("the MCP adapter refuses a page and a record of another account until the first page is read again", async () => {
  for (const change of [{ owner: "other" }, { workspaceId: "other" }]) {
    const account = { workspaceId: "host-workspace", owner: "owner" }
    const gateway = server(account)
    await gateway.findings({ workspaceId })
    await gateway.findings({ workspaceId, cursor: "more" })
    Object.assign(account, change)
    const changed = (failure: unknown) => failure instanceof GatewayError && failure.kind === "rejected" && failure.member === "account"
    await assert.rejects(gateway.findings({ workspaceId, cursor: "more" }), changed)
    await assert.rejects(gateway.finding(address), changed)
    await gateway.findings({ workspaceId })
    assert.equal((await gateway.finding(address)).finding.findingId, findingId)
  }
})

test("the MCP adapter tells whether the reader approved the finding", async () => {
  assert.equal((await server({ workspaceId, owner: record.finding.owner! }).finding(address)).own, true)
  assert.equal((await server({ workspaceId, owner: "other" }).finding(address)).own, undefined)
})

test("a record of a server that keeps the owner and the repository to itself is accepted", () => {
  const { owner: _owner, repository: _repository, ...rest } = record.finding
  assert.equal((reviewParsers.finding({ ...record, finding: rest }, "") as FindingRecord).finding.owner, undefined)
  assert.throws(() => reviewParsers.finding({ ...record, finding: { ...rest, owner: 5 } }, ""), /owner/)
  assert.throws(() => reviewParsers.findings({ items: [] }, ""), /next/)
})

test("the Reviews in memory answer the pages of their fixtures and refuse a cursor that is not theirs", async () => {
  const gateway = createReviewMemory({ pageSize: 2 })
  const first = await gateway.findings({ workspaceId })
  const last = await gateway.findings({ workspaceId, cursor: first.next })
  assert.deepEqual([first.items.length, last.items.length, last.next], [2, 1, null])
  await assert.rejects(gateway.findings({ workspaceId, cursor: "nonsense" }), /malformed/)
  await assert.rejects(gateway.findings({ workspaceId: "other", cursor: first.next }), /another workspace/)
  assert.deepEqual(await gateway.findings({ workspaceId: "other" }), { items: [], next: null })

  const newest = await gateway.finding(address)
  assert.deepEqual([newest.history.map(({ version }) => version), newest.before], [[2, 3], 2])
  const oldest = await gateway.finding({ ...address, before: newest.before })
  assert.deepEqual([oldest.history.map(({ version }) => version), oldest.before], [[1], null])
  await assert.rejects(gateway.finding({ ...address, scanId: last.items[0].scanId }), /unavailable/)

  assert.equal((await gateway.excerpt!({ ...address, digest })).excerpt?.line, 42)
  await assert.rejects(gateway.excerpt!({ ...address, digest: "other" }), /unavailable/)
  assert.equal(createReviewMemory({ excerpt: false }).excerpt, undefined)
  assert.equal((await createReviewMemory().findings({ workspaceId })).items.length, 3)
})
