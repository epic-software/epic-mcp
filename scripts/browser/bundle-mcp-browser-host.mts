import { fileURLToPath } from "node:url"

export type BrowserBundler = (options: { input: string; platform: "browser"; resolve: { alias: Record<string, string> } }) => Promise<{
  generate(options: { format: "es"; codeSplitting: false }): Promise<{ output: { type: string; code?: string }[] }>
  close(): Promise<void>
}>

export async function bundleBrowserHost(rolldown: BrowserBundler, bridgeEntry: string | URL) {
  const input = fileURLToPath(new URL("./mcp-browser-host.mjs", import.meta.url))
  const bundle = await rolldown({ input, platform: "browser",
    resolve: { alias: { "@modelcontextprotocol/ext-apps/app-bridge": fileURLToPath(bridgeEntry) } } })
  try {
    const { output } = await bundle.generate({ format: "es", codeSplitting: false })
    const script = output.find(item => item.type === "chunk")?.code
    if (script === undefined) throw new Error("The browser bridge did not emit JavaScript.")
    return script
  } finally {
    await bundle.close()
  }
}
