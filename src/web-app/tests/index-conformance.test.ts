import assert from "node:assert/strict"
import { test } from "node:test"
import { GatewayError } from "@epic/web-features/errors"
import { indexConformance, type ConformanceCall, type ConformanceFailure, type ConformanceServer,
  type ConformanceTarget } from "@epic/web-features/knowledge-index/conformance"
import type { IndexGateway } from "@epic/web-features/knowledge-index/gateway"
import { mcpIndexGateway } from "../src/features/index/gateway.ts"
import type { MessageBridge, ToolBridge, ToolResult } from "../src/tools/tool-client.ts"

const operations: Record<string, ConformanceCall["operation"]> = {
  index_catalog: "catalog", index_sources: "sources", index_document_read: "document", index_dossier_list: "dossiers", index_dossier_read: "dossier",
  index_dossier_page_read: "dossierPage", index_dossier_source_read: "dossierSource", index_dossier_activity: "dossierActivity",
  index_create: "createIndex", index_folder_create: "createFolder", index_upload: "upload", index_dossier_draft_read: "dossierDraft",
  index_dossier_save: "saveDossier", index_dossier_upload: "uploadSource", index_document_summary_request: "requestSummary",
  index_document_summary_status: "summaryStatus",
}

/** The failure as the Epic server, the MCP host or the connection produces it. */
function failed({ kind, message, code, writeOutcome }: ConformanceFailure): ToolResult {
  if (kind === "transport") throw new TypeError(message)
  if (kind === "host-refused") throw Object.assign(new Error("MCP error -32000: " + message), { code: -32000 })
  return { isError: true, content: [{ type: "text", text: message }], _meta: { "epic/failure": { code, writeOutcome } } }
}

/** A client whose conversation accepts every message. */
function bridge(server: ConformanceServer): ToolBridge & MessageBridge {
  return {
    getHostCapabilities: () => ({ message: { text: {} } }),
    sendMessage: async () => ({}),
    async callServerTool({ name, arguments: sent = {} }, options) {
      const { offset = 0, revisionId = null, pageId = null, beforeSequence = null } = sent as Partial<ConformanceCall["place"]>
      const answer = await server({ operation: operations[name], signal: options?.signal, place: { offset, revisionId, pageId, beforeSequence } })
      return "failure" in answer ? failed(answer.failure)
        : { content: [], structuredContent: answer.envelope as ToolResult["structuredContent"] }
    },
  }
}

const local: ConformanceTarget = { connect: server => mcpIndexGateway(bridge(server), "local", { connected: true, summariesAvailable: true }), hosted: true }
const connected: ConformanceTarget = { connect: server => mcpIndexGateway(bridge(server), undefined, { connected: true, summariesAvailable: true }),
  hosted: true, summaries: false }
for (const { name, run } of indexConformance(local)) test("the MCP adapter of a local Index conforms: " + name, run)
for (const { name, run } of indexConformance(connected)) test("the MCP adapter of a connected Index conforms: " + name, run)

const names = (target: ConformanceTarget) => indexConformance(target).map(({ name }) => name)
async function failures(target: ConformanceTarget) {
  const failed: string[] = []
  for (const { name, run } of indexConformance(target)) await run().catch(() => failed.push(name))
  return failed
}

/** The MCP adapter with some members changed on the way to the caller. */
function adapted(change: (gateway: IndexGateway) => Partial<IndexGateway>, target = local): ConformanceTarget {
  return { ...target, connect(server) {
    const gateway = target.connect(server)
    return { ...gateway, ...change(gateway) }
  } }
}

const readOnly = { creates: false, uploads: false, dossierEditing: false, summaries: false }
const reading = adapted(() => ({ createIndex: undefined, createFolder: undefined, upload: undefined, maximumUploadBytes: undefined,
  dossierEditing: undefined, summaries: undefined }))

test("the conformance options of Index default to every case", () => {
  assert.equal(new Set(names(local)).size, names(local).length)
  assert.deepEqual(names({ ...local, writes: true, wording: true, creates: true, uploads: true, dossierEditing: true, summaries: true }), names(local))
  assert.deepEqual([local, connected, { ...reading, ...readOnly, hosted: false, wording: false }].map(target => names(target).length), [157, 144, 67])
})

test("an Index adapter that only reads leaves the other operations out, and the options are claims that the suite checks", async () => {
  assert.deepEqual(await failures({ ...reading, ...readOnly, hosted: false, wording: false }), [])
  const absent = ["the gateway leaves out new indexes and folders", "the gateway leaves out uploads", "the gateway leaves out dossier editing",
    "the gateway leaves out summaries"]
  assert.deepEqual(names({ ...reading, ...readOnly }).filter(name => name.startsWith("the gateway")), absent)
  assert.deepEqual(await failures({ ...local, ...readOnly }), absent)
  const missing = await failures(reading)
  for (const operation of ["createIndex", "createFolder", "upload", "dossierDraft", "saveDossier", "uploadSource", "requestSummary", "summaryStatus"])
    assert.ok(missing.includes(operation + " returns the value of its envelope"), operation)
})

test("an Index adapter that shows a text with its window, or a first window alone, fails", async () => {
  const first = adapted(gateway => ({ document: async (request, options) => {
    try {
      return await gateway.document(request, options)
    } catch (failure) {
      if (options?.signal?.aborted || !(failure instanceof GatewayError) || failure.kind !== "invalid-response") throw failure
      return { markdown: "" }
    }
  } }))
  assert.deepEqual(await failures(first), ["document refuses an answer without the agreed shape", "a text refuses a window that does not go on"])
  const windowed = adapted(gateway => ({ dossierPage: async (...args) => ({ ...await gateway.dossierPage(...args), window: { nextOffset: null } }) }))
  assert.deepEqual(await failures(windowed), ["dossierPage returns the value of its envelope", "dossierPage joins its windows in order"])
})
