import { randomBytes } from "node:crypto"
import { readFileSync } from "node:fs"
import { createServer } from "node:http"
import { dirname, isAbsolute, resolve } from "node:path"
import { fileURLToPath } from "node:url"

export async function startMcpApp({ publishedHost, title, modules, launchTool, resourceUris = [], uiPath,
  Client, StdioClientTransport, rolldown, bridgeEntry }) {
  if (!publishedHost) throw new Error("Pass the path to the published Epic.Mcp.Host.dll.")
  if (uiPath && !isAbsolute(uiPath)) throw new Error("The UI override must be an absolute HTML path.")

  const mimeType = "text/html;profile=mcp-app"
  const token = randomBytes(32).toString("hex")
  const client = new Client({ name: title + " browser host", version: "1.0.0" }, {
    capabilities: { extensions: { "io.modelcontextprotocol/ui": { mimeTypes: [mimeType] } } },
  })
  const modulesRoot = resolve(dirname(publishedHost), "modules")
  const env = { MCP_MODULES: modules, MCP_MODULE_ROOT: modulesRoot }
  for (const key of ["EPIC_DATABASE", "MCP_ALLOWED_ACTIONS", "EPIC_ADO_PAT", "EPIC_PROJECT_KEY"]) {
    if (process.env[key] !== undefined) env[key] = process.env[key]
  }
  const transport = new StdioClientTransport({
    command: "dotnet", args: [resolve(publishedHost)], stderr: "pipe", env,
  })
  transport.stderr.pipe(process.stderr)

  const hostPage = `<!doctype html><html lang="en" data-bridge-token="${token}">
  <meta charset="utf-8"><meta name="viewport" content="width=device-width,initial-scale=1">
  <title>${title}</title>
  <style>body{margin:0} iframe{display:block;width:100%;height:100dvh;border:0}
  #status{position:fixed;inset:1rem auto auto 1rem;background:Canvas;color:CanvasText;padding:.5rem}</style>
  <iframe title="${title}" sandbox="allow-scripts allow-forms"></iframe>
  <p id="status" role="status">Opening ${title}...</p>
  <script type="module" src="/host.js"></script></html>`

  function send(response, type, body) {
    response.setHeader("Content-Type", type)
    response.end(body)
  }

  async function readJson(request) {
    const chunks = []
    let size = 0
    for await (const chunk of request) {
      size += chunk.length
      if (size > (request.url === "/tool" ? 15 : 2) * 1024 * 1024) throw new Error("Request is too large.")
      chunks.push(chunk)
    }
    return JSON.parse(Buffer.concat(chunks).toString())
  }

  let server
  let stopping = false
  async function stop() {
    if (stopping) return
    stopping = true
    server?.close()
    await client.close()
  }
  process.once("SIGINT", stop)
  process.once("SIGTERM", stop)

  try {
    await client.connect(transport)
    const { tools } = await client.listTools()
    const open = tools.find(tool => tool.name === launchTool)
    const uri = open?._meta?.ui?.resourceUri
    if (typeof uri !== "string" || !uri.startsWith("ui://")) {
      throw new Error("The published server did not advertise " + title + ".")
    }
    const allowedTools = new Set(tools.filter(tool => tool._meta?.ui?.visibility?.includes("app")
      && (!tool._meta.ui.resourceUri || tool._meta.ui.resourceUri === uri)).map(tool => tool.name))
    const { contents } = await client.readResource({ uri })
    const view = contents.find(item => item.uri === uri && item.mimeType === mimeType && typeof item.text === "string")
    if (!view) throw new Error("Epic did not return HTML for " + title + ".")

    const entry = fileURLToPath(new URL("./mcp-browser-host.mjs", import.meta.url))
    const bundle = await rolldown({ input: entry, platform: "browser",
      resolve: { alias: { "@modelcontextprotocol/ext-apps/app-bridge": fileURLToPath(bridgeEntry) } } })
    const { output } = await bundle.generate({ format: "es", codeSplitting: false })
    await bundle.close()
    const script = output.find(item => item.type === "chunk").code

    server = createServer(async (request, response) => {
      const authority = "127.0.0.1:" + server.address().port
      response.setHeader("Cache-Control", "no-store")
      response.setHeader("X-Content-Type-Options", "nosniff")
      if (request.headers.host !== authority) return response.writeHead(403).end()

      try {
        if (request.method === "GET") {
          if (request.url === "/") {
            response.setHeader("Content-Security-Policy", "default-src 'none'; script-src 'self'; style-src 'unsafe-inline'; frame-src 'self'; connect-src 'self'; frame-ancestors 'none'; base-uri 'none'")
            return send(response, "text/html; charset=utf-8", hostPage)
          }
          if (request.url === "/host.js") return send(response, "text/javascript; charset=utf-8", script)
          if (request.url === "/view") {
            response.setHeader("Content-Security-Policy", "default-src 'none'; script-src 'unsafe-inline'; style-src 'unsafe-inline'; font-src data:; img-src data:; connect-src 'none'; frame-ancestors 'self'; base-uri 'none'; form-action 'none'")
            return send(response, "text/html; charset=utf-8", uiPath ? readFileSync(uiPath, "utf8") : view.text)
          }
          return response.writeHead(404).end()
        }

        if (request.method !== "POST" || request.headers.origin !== "http://" + authority
          || request.headers["x-epic-bridge"] !== token || request.headers["content-type"] !== "application/json") {
          return response.writeHead(403).end()
        }

        const params = await readJson(request)
        let result
        if (request.url === "/launch") result = await client.callTool({ name: launchTool, arguments: {} })
        else if (request.url === "/tool" && allowedTools.has(params?.name)) {
          result = await client.callTool({ name: params.name, arguments: params.arguments ?? {} })
        } else if (request.url === "/resource" && resourceUris.includes(params?.uri)) {
          result = await client.readResource({ uri: params.uri })
        } else return response.writeHead(404).end()
        return send(response, "application/json; charset=utf-8", JSON.stringify(result))
      } catch {
        response.writeHead(502).end()
      }
    })
    await new Promise((ready, reject) => {
      server.once("error", reject)
      server.listen(0, "127.0.0.1", ready)
    })
    console.log(title + ": http://127.0.0.1:" + server.address().port)
  } catch (error) {
    await stop()
    throw error
  }
}
