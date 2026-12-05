import { randomBytes, timingSafeEqual } from "node:crypto"
import { readFile } from "node:fs/promises"
import { createServer } from "node:http"
import { isAbsolute, resolve } from "node:path"
import { fileURLToPath } from "node:url"

export async function startMcpApp({ publishedHost, title, modules, launchers, resourceUris = [], uiPath,
  Client, StdioClientTransport, rolldown, bridgeEntry }) {
  if (!publishedHost) throw new Error("Pass the path to the published Epic.Mcp.Host.dll.")
  if (uiPath && !isAbsolute(uiPath)) throw new Error("The UI override must be an absolute HTML path.")
  if (uiPath) await readUiOverride(uiPath)
  const hostPort = resolvePort(process.env.EPIC_BROWSER_PORT)

  const mimeType = "text/html;profile=mcp-app"
  const token = randomBytes(32).toString("hex")
  // The host page embeds the bridge token, so the page itself needs a secret: the key in the printed link.
  // Without it any local process or user could fetch the page and call tools with this launch's session.
  const pageKey = randomBytes(24).toString("base64url")
  const client = new Client({ name: title + " browser host", version: "1.0.0" }, {
    capabilities: { extensions: { "io.modelcontextprotocol/ui": { mimeTypes: [mimeType] } } },
  })
  const env = { MCP_MODULES: modules }
  for (const key of ["EPIC_DATABASE", "MCP_DEFAULT_MODULE", "MCP_ALLOWED_ACTIONS", "MCP_ALLOWED_WORKSPACES", "EPIC_ADO_PAT", "EPIC_GITHUB_TOKEN",
    "EPIC_PROVIDER_CREDENTIAL_SCOPES"]) {
    if (process.env[key] !== undefined) env[key] = process.env[key]
  }
  const transport = new StdioClientTransport({
    command: "dotnet", args: [resolve(publishedHost)], stderr: "pipe", env,
  })
  transport.stderr.pipe(process.stderr)

  // The app view is served from a second loopback origin. A cross-origin frame cannot read the host page
  // or its bridge token, and unlike a sandboxed same-origin frame it keeps a real origin, which browsers
  // that refuse opaque-origin frames (such as the Claude desktop app's browser pane) still render.
  // Chromium warns that allow-scripts with allow-same-origin can escape the sandbox; that applies to a
  // same-origin frame, which this is not. The sandbox still blocks popups, modals and top navigation.
  function hostPage(viewUrl) {
    return `<!doctype html><html lang="en" data-bridge-token="${token}" data-view-url="${viewUrl}">
  <meta charset="utf-8"><meta name="viewport" content="width=device-width,initial-scale=1">
  <title>${title}</title>
  <style>body{margin:0} iframe{display:block;width:100%;height:100dvh;border:0}
  #status{position:fixed;inset:1rem auto auto 1rem;background:Canvas;color:CanvasText;padding:.5rem}</style>
  <iframe title="${title}" sandbox="allow-scripts allow-forms allow-same-origin"></iframe>
  <p id="status" role="status">Opening ${title}...</p>
  <script type="module" src="/host.js"></script></html>`
  }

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

  const authority = instance => "127.0.0.1:" + instance.address().port
  const origin = instance => "http://" + authority(instance)
  function listen(instance, port) {
    return new Promise((ready, reject) => {
      instance.once("error", reject)
      instance.listen(port, "127.0.0.1", ready)
    })
  }

  let server
  let viewServer
  let stopping = false
  async function stop() {
    if (stopping) return
    stopping = true
    process.off("SIGINT", stop)
    process.off("SIGTERM", stop)
    server?.close()
    viewServer?.close()
    await client.close()
  }
  process.once("SIGINT", stop)
  process.once("SIGTERM", stop)

  try {
    await client.connect(transport)
    const { tools } = await client.listTools()
    const launch = launchers.find(candidate => tools.some(tool => tool.name === candidate.name))
    const open = tools.find(tool => tool.name === launch?.name)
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

    viewServer = createServer(async (request, response) => {
      response.setHeader("Cache-Control", "no-store")
      response.setHeader("X-Content-Type-Options", "nosniff")
      response.setHeader("Referrer-Policy", "no-referrer")
      if (request.headers.host !== authority(viewServer)) return response.writeHead(403).end()
      if (request.method !== "GET" || request.url !== "/view") return response.writeHead(404).end()
      response.setHeader("Content-Security-Policy", "default-src 'none'; script-src 'unsafe-inline'; style-src 'unsafe-inline'; font-src data:; img-src data:; connect-src 'none'; frame-ancestors " + origin(server) + "; base-uri 'none'; form-action 'none'")
      try {
        return send(response, "text/html; charset=utf-8", uiPath ? await readUiOverride(uiPath) : view.text)
      } catch {
        response.statusCode = 503
        return send(response, "text/plain; charset=utf-8", "The UI override is temporarily unavailable.")
      }
    })

    server = createServer(async (request, response) => {
      response.setHeader("Cache-Control", "no-store")
      response.setHeader("X-Content-Type-Options", "nosniff")
      // The page address carries the key. Keep it out of the Referer of the view frame and of opened links.
      response.setHeader("Referrer-Policy", "no-referrer")
      if (request.headers.host !== authority(server)) return response.writeHead(403).end()

      try {
        if (request.method === "GET") {
          const [path, query = ""] = request.url.split("?", 2)
          if (path === "/") {
            if (!sameSecret(new URLSearchParams(query).get("key"), pageKey)) {
              response.statusCode = 403
              return send(response, "text/plain; charset=utf-8", "Open the link this launcher printed. Its key changes on every launch.")
            }
            response.setHeader("Content-Security-Policy", "default-src 'none'; script-src 'self'; style-src 'unsafe-inline'; frame-src " + origin(viewServer) + "; connect-src 'self'; frame-ancestors 'none'; base-uri 'none'")
            return send(response, "text/html; charset=utf-8", hostPage(origin(viewServer) + "/view"))
          }
          if (request.url === "/host.js") return send(response, "text/javascript; charset=utf-8", script)
          return response.writeHead(404).end()
        }

        if (request.method !== "POST" || request.headers.origin !== origin(server)
          || !sameSecret(request.headers["x-epic-bridge"], token) || request.headers["content-type"] !== "application/json") {
          return response.writeHead(403).end()
        }

        const params = await readJson(request)
        let result
        if (request.url === "/launch") result = await client.callTool({ name: launch.name, arguments: launch.arguments ?? {} })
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
    await listen(server, hostPort)
    await listen(viewServer, 0)
    const url = origin(server) + "/?key=" + pageKey
    console.log(title + ": " + url)
    return { url, stop }
  } catch (error) {
    await stop()
    throw error
  }
}

function readUiOverride(path) {
  return readFile(path, "utf8").catch(cause => {
    throw new Error("The UI override must name a readable HTML file.", { cause })
  })
}

function sameSecret(value, secret) {
  if (typeof value !== "string") return false
  const given = Buffer.from(value)
  const expected = Buffer.from(secret)
  return given.length === expected.length && timingSafeEqual(given, expected)
}

function resolvePort(value) {
  if (value === undefined || value === "") return 0
  const port = Number(value)
  if (!Number.isInteger(port) || port < 1 || port > 65535) {
    throw new Error("EPIC_BROWSER_PORT must be a port number from 1 to 65535.")
  }
  return port
}
