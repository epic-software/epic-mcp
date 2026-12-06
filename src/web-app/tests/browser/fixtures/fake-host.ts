import { AppBridge } from "@modelcontextprotocol/ext-apps/app-bridge"
import { parsers } from "../../web-wire-parsers"

type Call = Parameters<NonNullable<AppBridge["oncalltool"]>>[0]
type Result = Awaited<ReturnType<NonNullable<AppBridge["oncalltool"]>>>
export type Tool = (args: Call["arguments"], name: string) => Result | undefined | Promise<Result | undefined>

const unparsed = new WeakSet<object>()

/** Marks a reply a case makes malformed on purpose. The fake host passes it to the app unparsed. */
export function malformed<T extends object>(reply: T): T {
  unparsed.add(reply)
  return reply
}

/**
 * Parses a successful reply with the app's parser for the tool, so a hand-written reply that drifts from the host's
 * shape fails at its source. The failure is also recorded on the page, for a case in which no assertion reads the reply.
 */
export function parsed<T extends { isError?: boolean; structuredContent?: unknown }>(tool: string, reply: T): T {
  if (reply.isError || unparsed.has(reply)) return reply
  try {
    if (!Object.hasOwn(parsers, tool)) throw new Error("the fake host has no parser for it")
    parsers[tool](reply.structuredContent, "")
  } catch (failure) {
    const message = `The fake ${tool} reply does not parse: ${failure instanceof Error ? failure.message : String(failure)}`
    document.documentElement.dataset.unparsedFakeReply = message
    throw new Error(message)
  }
  return reply
}

export function fakeHost({ tools }: { tools: Record<string, Tool> }) {
  const bridge = new AppBridge(null, { name: "Epic test host", version: "1.0.0" },
    { serverTools: {}, serverResources: {} }, { hostContext: { theme: "light" } })
  bridge.oncalltool = async ({ name, arguments: args }) => {
    const handler = Object.hasOwn(tools, name) ? tools[name] : undefined
    const reply = await handler?.(args, name)
    if (!reply) throw new Error("Unexpected tool or arguments: " + name)
    return parsed(name, reply)
  }
  return bridge
}
