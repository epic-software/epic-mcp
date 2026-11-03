import { createServer } from "node:http"
import { createReadStream, existsSync, statSync } from "node:fs"
import { extname, resolve, sep } from "node:path"

import { createApiHandler } from "./api.ts"
import { ModelStore } from "./store.ts"

const root = resolve("dist")
if (!existsSync(resolve(root, "index.html"))) throw new Error("Run npm run build before npm start.")
const store = new ModelStore()
const api = createApiHandler(store)
const contentTypes: Record<string, string> = { ".html": "text/html", ".js": "text/javascript", ".css": "text/css", ".svg": "image/svg+xml", ".png": "image/png", ".ico": "image/x-icon" }
const server = createServer((request, response) => {
  if (request.url?.startsWith("/api/")) {
    void api(request, response)
    return
  }
  let path: string
  try {
    path = resolve(root, `.${decodeURIComponent(new URL(request.url ?? "/", "http://localhost").pathname)}`)
  } catch {
    response.writeHead(400).end()
    return
  }
  if (path !== root && !path.startsWith(root + sep)) {
    response.writeHead(403).end()
    return
  }
  if (!existsSync(path) || !statSync(path).isFile()) path = resolve(root, "index.html")
  response.writeHead(200, { "Content-Type": `${contentTypes[extname(path)] ?? "application/octet-stream"}; charset=utf-8` })
  createReadStream(path).pipe(response)
})
server.listen(3000, "127.0.0.1", () => console.log("DDD model: http://127.0.0.1:3000"))
function close() { server.close(() => { store.close(); process.exit(0) }) }
process.on("SIGINT", close)
process.on("SIGTERM", close)
