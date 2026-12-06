import { AppBridge } from "@modelcontextprotocol/ext-apps/app-bridge"

type Call = Parameters<NonNullable<AppBridge["oncalltool"]>>[0]
type Result = Awaited<ReturnType<NonNullable<AppBridge["oncalltool"]>>>
export type Tool = (args: Call["arguments"], name: string) => Result | undefined | Promise<Result | undefined>

export function fakeHost({ tools }: { tools: Record<string, Tool> }) {
  const bridge = new AppBridge(null, { name: "Epic test host", version: "1.0.0" },
    { serverTools: {}, serverResources: {} }, { hostContext: { theme: "light" } })
  bridge.oncalltool = async ({ name, arguments: args }) => {
    const handler = Object.hasOwn(tools, name) ? tools[name] : undefined
    const reply = await handler?.(args, name)
    if (!reply) throw new Error("Unexpected tool or arguments: " + name)
    return reply
  }
  return bridge
}
