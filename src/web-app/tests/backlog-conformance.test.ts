import assert from "node:assert/strict"
import { test } from "node:test"
import { GatewayError } from "@epic/web-features/errors"
import { backlogConformance, type ConformanceCall, type ConformanceFailure, type ConformanceServer, type ConformanceTarget } from "@epic/web-features/backlog/conformance"
import type { BacklogGateway } from "@epic/web-features/backlog/gateway"
import { mcpBacklogGateway } from "../src/features/backlog/gateway.ts"
import type { ToolBridge, ToolResult } from "../src/tools/tool-client.ts"

const operations: Record<string, ConformanceCall["operation"]> = {
  backlog_catalog: "catalog", backlog_read: "read", backlog_change: "change", backlog_decide: "decide", backlog_requirement_save: "saveRequirement",
}

/** The failure as the Epic server, the MCP host or the connection produces it. */
function failed({ kind, message, code, writeOutcome }: ConformanceFailure): ToolResult {
  if (kind === "transport") throw new TypeError(message)
  if (kind === "host-refused") throw Object.assign(new Error("MCP error -32000: " + message), { code: -32000 })
  return { isError: true, content: [{ type: "text", text: message }], _meta: { "epic/failure": { code, writeOutcome } } }
}

function bridge(server: ConformanceServer): ToolBridge {
  return {
    async callServerTool({ name, arguments: args }, options) {
      const answer = await server({ operation: operations[name], cursor: args?.cursor as string | undefined, signal: options?.signal })
      return "failure" in answer ? failed(answer.failure)
        : { content: [], structuredContent: answer.envelope as ToolResult["structuredContent"] }
    },
  }
}

for (const { name, run } of backlogConformance({ connect: server => mcpBacklogGateway(bridge(server)), hosted: true }))
  test("@requirement:backlog-gateway the MCP adapter conforms: " + name, run)

const standard: ConformanceTarget = { connect: server => mcpBacklogGateway(bridge(server)), hosted: true }
const writes = ["change", "decide", "saveRequirement"]
const names = (target: ConformanceTarget) => backlogConformance(target).map(({ name }) => name)

/** The names of the cases that this target fails. */
async function failures(target: ConformanceTarget) {
  const failed: string[] = []
  for (const { name, run } of backlogConformance(target)) await run().catch(() => failed.push(name))
  return failed
}

/** The MCP adapter with every failure or some calls changed on the way to the caller. */
function adapted(change: (gateway: BacklogGateway) => Partial<BacklogGateway>): ConformanceTarget {
  return { ...standard, connect(server) {
    const gateway = standard.connect(server)
    return { ...gateway, ...change(gateway) }
  } }
}

test("@requirement:backlog-gateway the conformance options default to every case", () => {
  assert.equal(names(standard).length, 53)
  assert.deepEqual(names({ ...standard, writes: true, wording: true, paged: true }), names(standard))
})

test("@requirement:backlog-gateway a read-only adapter skips the write cases and has to refuse every write itself", async () => {
  const refuse = async () => { throw new GatewayError("write-rejected", "Backlog is read-only here.", { writeOutcome: "NotCommitted" }) }
  const readOnly = adapted(() => ({ change: refuse, decide: refuse, saveRequirement: refuse }))
  assert.deepEqual(names({ ...readOnly, writes: false }).sort(), [
    ...names(standard).filter(name => !writes.some(write => name.startsWith(write + " "))),
    ...writes.map(write => write + " is refused without a request")].sort())
  assert.deepEqual(await failures({ ...readOnly, writes: false }), [])
  // The option is a claim that the suite checks: an adapter that does send its writes fails it, and so does one that leaves the outcome open.
  assert.deepEqual(await failures({ ...standard, writes: false }), writes.map(write => write + " is refused without a request"))
  const unclear = async () => { throw new GatewayError("rejected", "Backlog is read-only here.") }
  assert.deepEqual(await failures({ ...readOnly, ...adapted(() => ({ change: unclear, decide: refuse, saveRequirement: refuse })), writes: false }),
    ["change is refused without a request"])
})

test("@requirement:backlog-gateway an adapter that calls a lost write not committed fails the case of the repeat", async () => {
  const eager = adapted(gateway => ({ change: (...args) => gateway.change(...args).catch((failure: GatewayError) => {
    throw failure.kind === "transport" ? new GatewayError("write-rejected", failure.message, { writeOutcome: "NotCommitted" }) : failure
  }) }))
  assert.deepEqual(await failures(eager), ["change reports a failure of the kind transport", "change stays unknown when a repeat of an unknown attempt is refused"])
})

test("@requirement:backlog-gateway a transport without the words of its server still has to report the kind, the code and the outcome", async () => {
  function through(translate: (failure: GatewayError) => GatewayError) {
    return adapted(gateway => Object.fromEntries(Object.entries(gateway).map(([name, call]) => [name, (...args: unknown[]) =>
      (call as (...args: unknown[]) => Promise<unknown>)(...args).catch((failure: unknown) => {
        throw failure instanceof GatewayError ? translate(failure) : failure
      })])))
  }
  const silent = through(({ kind, code, writeOutcome }) => new GatewayError(kind, "The request failed.", { code, writeOutcome }))
  const reports = names(standard).filter(name => / reports /.test(name))
  assert.deepEqual(names({ ...silent, wording: false }), names(standard))
  assert.deepEqual(await failures(silent), reports)
  assert.deepEqual(await failures({ ...silent, wording: false }), [])
  // Without the code or the outcome the same cases that carry one fail again.
  const vague = through(({ kind }) => new GatewayError(kind, "The request failed."))
  assert.deepEqual(await failures({ ...vague, wording: false }), reports.filter(name => /kind rejected|write outcome/.test(name)))
  const mistaken = through(({ code, writeOutcome }) => new GatewayError("invalid-response", "The request failed.", { code, writeOutcome }))
  assert.deepEqual(await failures({ ...mistaken, wording: false }), reports)
})

test("@requirement:backlog-gateway a transport with its own codes for a failed write states them, and everything else is still compared", async () => {
  const codes = { NotCommitted: "write_not_committed", Unknown: "write_unknown" }
  /** An adapter whose transport reports an outcome under its own code, whatever code the server used. */
  function through(translate: (failure: GatewayError) => GatewayError) {
    return adapted(gateway => Object.fromEntries((["change", "decide", "saveRequirement"] as const).map(name => [name, (...args: unknown[]) =>
      (gateway[name] as (...args: unknown[]) => Promise<unknown>)(...args).catch((failure: unknown) => {
        throw failure instanceof GatewayError && (failure.writeOutcome === "NotCommitted" || failure.writeOutcome === "Unknown") ? translate(failure) : failure
      })])))
  }
  const own = through(({ kind, message, writeOutcome }) => new GatewayError(kind, message, { writeOutcome, code: codes[writeOutcome as keyof typeof codes] }))
  const affected = names(standard).filter(name => /write outcome (NotCommitted|Unknown)/.test(name))
  assert.equal(affected.length, 6)
  assert.deepEqual(names({ ...own, codes }), names(standard))
  assert.deepEqual(await failures(own), affected)
  assert.deepEqual(await failures({ ...own, codes }), [])
  // An adapter that passes on what it is given conforms with any codes.
  assert.deepEqual(await failures({ ...standard, codes }), [])
  // The stated code, the kind, the outcome and the words still have to arrive.
  const code = ({ writeOutcome }: GatewayError) => codes[writeOutcome as keyof typeof codes]
  for (const translate of [
    ({ kind, message, writeOutcome }) => new GatewayError(kind, message, { writeOutcome, code: "other" }),
    failure => new GatewayError("invalid-response", failure.message, { writeOutcome: failure.writeOutcome, code: code(failure) }),
    failure => new GatewayError(failure.kind, failure.message, { code: code(failure) }),
    failure => new GatewayError(failure.kind, "The request failed.", { writeOutcome: failure.writeOutcome, code: code(failure) }),
  ] satisfies ((failure: GatewayError) => GatewayError)[])
    assert.deepEqual(await failures({ ...through(translate), codes }), affected)
})

test("@requirement:backlog-gateway a server that joins the pages itself skips that one case", async () => {
  const joined = "read joins the pages of a large review"
  assert.deepEqual(names({ ...standard, paged: false }), names(standard).filter(name => name !== joined))
  assert.deepEqual(await failures({ ...standard, paged: false }), [])
})
