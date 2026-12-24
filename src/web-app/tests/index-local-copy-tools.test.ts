import assert from "node:assert/strict"
import { test } from "node:test"
import { ToolError } from "../src/tools/tool-client.ts"
import { asksToCompareAgain, refusedWithoutHost } from "../src/features/index/local-copy/local-copy.ts"
import { createLocalCopyTools, localCopyParsers } from "../src/features/index/local-copy/local-copy-tools.ts"
import { createPublishFlow } from "../src/features/index/local-copy/publish-flow.ts"
import { comparison, index, step, thing, transfer } from "./index-local-copy-fixtures.ts"

const dossierId = "20000000-0000-0000-0000-000000000001"

function bridge(...answers: unknown[]) {
  const sent: { name: string; arguments?: Record<string, unknown> }[] = []
  return {
    sent,
    async callServerTool(params: { name: string; arguments?: Record<string, unknown> }) {
      sent.push(params)
      return { content: [], structuredContent: answers.shift() as Record<string, unknown> }
    },
  }
}

test("a comparison and a transfer parse with every member the server sends", () => {
  const full = comparison({
    dossierId, plan: "publish-v1.mine.abc@epic://index/guide",
    things: [thing("dossier", dossierId, "changedInBoth", { localRevision: "revision-1", hostRevision: "revision-2" }),
      thing("document", "7k3m9q2d", "clash", { folder: "Evidence", note: "The host holds another document with this filename." }),
      thing("document", "9q2d7k3m", "onlyLocal", { folder: "Evidence", title: "Field notes", description: "What was measured." })],
    wouldSend: [{ ...step("dossier", dossierId), previousRevision: "revision-2", revision: "revision-3" }],
    wouldLeave: [{ ...step("document", "7k3m9q2d", "left", "The filename is taken."), folder: "Evidence" }],
  })
  assert.deepEqual(localCopyParsers.index_local_copy_compare(full, ""), full)

  const stopped = transfer({ steps: [step("folder", "Evidence", "alreadyThere")], complete: false, stopped: "The host is not reachable." })
  assert.deepEqual(localCopyParsers.index_local_copy_fetch(stopped, ""), stopped)
  const lost = transfer({ steps: [step("document", "7k3m9q2d", "unconfirmed", "The answer of the host was lost.")], complete: false, stopped: "The host did not answer." })
  assert.deepEqual(localCopyParsers.index_local_copy_fetch(lost, ""), lost)
  assert.deepEqual(localCopyParsers.index_local_copy_publish(lost, ""), lost)
  const asked = transfer({ complete: false, requiresConfirmation: true, question: "Publish 1 dossier?" })
  assert.deepEqual(localCopyParsers.index_local_copy_publish(asked, ""), asked)
})

test("a result of another shape fails by the name of the member", () => {
  const parse = localCopyParsers.index_local_copy_compare
  assert.throws(() => parse({ ...comparison(), plan: undefined }, ""), /plan must be text, received nothing/)
  assert.throws(() => parse({ ...comparison(), things: [{ ...thing("folder", "Evidence", "same"), state: "OnlyLocal" }] }, ""), /things\[0\]\.state must be one of/)
  assert.throws(() => parse({ ...comparison(), things: [{ ...thing("document", "one", "onlyLocal"), title: undefined }] }, ""), /things\[0\]\.title must be text, received nothing/)
  assert.throws(() => parse({ ...comparison(), wouldSend: [{ ...step("document", "one"), folder: undefined }] }, ""), /wouldSend\[0\]\.folder must be text, received nothing/)
  assert.throws(() => localCopyParsers.index_local_copy_fetch({ ...transfer(), steps: [{ ...step("folder", "Evidence"), fate: "sent" }] }, ""), /steps\[0\]\.fate must be one of/)
  assert.throws(() => localCopyParsers.index_local_copy_publish({ ...transfer(), complete: "yes" }, ""), /complete must be true or false/)
})

test("each tool gets the index by name, a choice only when one was made, and never a storage", async () => {
  const app = bridge(comparison(), comparison({ dossierId }), transfer(), transfer({ dossierId }), transfer(), transfer())
  const tools = createLocalCopyTools(app as never)

  await tools.compare({ ...index, forFetch: true })
  await tools.compare({ ...index, dossierId, publishMine: true })
  await tools.fetch(index)
  await tools.fetch({ ...index, dossierId, takeHost: true })
  await tools.publish(index, "plan")
  await tools.publish(index, "plan", true)

  assert.deepEqual(app.sent, [
    { name: "index_local_copy_compare", arguments: { ...index, forFetch: true } },
    { name: "index_local_copy_compare", arguments: { ...index, dossierId, publishMine: true } },
    { name: "index_local_copy_fetch", arguments: { ...index } },
    { name: "index_local_copy_fetch", arguments: { ...index, dossierId, takeHost: true } },
    { name: "index_local_copy_publish", arguments: { plan: "plan" } },
    { name: "index_local_copy_publish", arguments: { plan: "plan", confirmed: true } },
  ])
})

test("a refusal brings what local Epic named in the failure metadata, and a message alone names nothing", async () => {
  const failure = (member?: string) => ({ code: "MOD103", failure: "Validation", message: "Refused.", writeOutcome: null, ...(member ? { member } : {}) })
  const answers = [failure("connection"), failure("plan"), failure()]
  const tools = createLocalCopyTools({
    async callServerTool() {
      return { isError: true, _meta: { "epic/failure": answers.shift() },
        content: [{ type: "text", text: "This installation is not connected to a host. Compare again." }] }
    },
  } as never)
  const refused = async () => tools.compare(index).then(() => assert.fail("The comparison was not refused."), (error: unknown) => error)

  const [connection, plan, unnamed] = [await refused(), await refused(), await refused()]
  assert.ok(connection instanceof ToolError && plan instanceof ToolError && unnamed instanceof ToolError)
  assert.deepEqual([connection.member, plan.member, unnamed.member], ["connection", "plan", undefined])
  assert.deepEqual([connection, plan, unnamed].map(refusedWithoutHost), [true, false, false])
  assert.deepEqual([connection, plan, unnamed].map(asksToCompareAgain), [false, true, false])
})

test("a mismatched publish question or receipt forces a new comparison", async () => {
  for (const answer of [
    transfer({ index: { ...index, shortKey: "handbook" } }),
    transfer({ index: { ...index, workspaceId: "another" } }),
    transfer({ dossierId, requiresConfirmation: true, question: "Send?" }),
  ]) {
    const app = bridge(comparison({ plan: "first" }), answer, comparison({ plan: "second" }))
    const flow = createPublishFlow(createLocalCopyTools(app as never), index, () => {})
    await flow.start()
    await flow.publish()
    const result = flow.getSnapshot()
    assert.ok(result.phase === "review")
    assert.equal(result.comparison.plan, "second")
    assert.match(result.lost ?? "", /different index or dossier/)
  }
})

test("an answer for another index or another dossier is refused", async () => {
  const other = { ...index, shortKey: "handbook" }
  const tools = createLocalCopyTools(bridge(comparison({ index: other }), transfer({ index: other }), comparison(),
    comparison({ index: { workspaceId: index.workspaceId.toUpperCase(), shortKey: "GUIDE" } })) as never)

  await assert.rejects(tools.compare(index), /different index or dossier/)
  await assert.rejects(tools.fetch(index), /different index or dossier/)
  await assert.rejects(tools.compare({ ...index, dossierId }), /different index or dossier/)
  // One index, written in another case.
  assert.equal((await tools.compare(index)).onThisPc, true)
})
