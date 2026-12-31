import { writeFile } from "node:fs/promises"
import { rolldown } from "rolldown"
import { bundleBrowserHost } from "../../scripts/browser/bundle-mcp-browser-host.mts"

const script = await bundleBrowserHost(rolldown, import.meta.resolve("@modelcontextprotocol/ext-apps/app-bridge"))
await writeFile(new URL("./dist-mcp/dashboard-host.js", import.meta.url), script)
