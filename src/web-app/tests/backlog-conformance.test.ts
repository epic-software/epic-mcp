import { test } from "node:test"
import { backlogConformance, type ConformanceCall, type ConformanceFailure, type ConformanceServer } from "@epic/web-features/backlog/conformance"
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
