import assert from "node:assert/strict"
import { spawn } from "node:child_process"
import { readFileSync } from "node:fs"
import { createInterface } from "node:readline"

const { transport } = JSON.parse(readFileSync(0, "utf8").trim())
const [host] = process.argv.slice(2)
const child = spawn(transport.command, [...transport.args.slice(0, 2), host], {
  cwd: transport.cwd ?? undefined,
  env: { ...process.env, ...transport.env },
  stdio: ["pipe", "pipe", "inherit"],
  windowsHide: true
})
const closed = new Promise(resolve => child.once("close", resolve))
let failure
child.on("error", error => { failure = error.message })
child.stdin.on("error", error => { failure ??= error.message })
const deadline = setTimeout(() => {
  failure = "Epic did not respond within 30 seconds."
  child.kill()
}, 30_000)
const lines = createInterface({ input: child.stdout, crlfDelay: Infinity })
const responses = lines[Symbol.asyncIterator]()
let nextId = 0

function send(message) {
  child.stdin.write(JSON.stringify({ jsonrpc: "2.0", ...message }) + "\n")
}

async function request(method, params) {
  const id = ++nextId
  send({ id, method, params })
  while (true) {
    const { value, done } = await responses.next()
    if (done) throw new Error(failure ?? "Epic closed stdio before replying to " + method)
    const message = JSON.parse(value)
    if (message.id !== id) continue
    if (message.error) throw new Error(method + " failed. " + message.error.message)
    return message.result
  }
}

async function call(name) {
  const result = await request("tools/call", { name, arguments: {} })
  assert(!result.isError, name + " returned a tool error.")
  return result.structuredContent
}

try {
  const init = await request("initialize", {
    protocolVersion: "2025-11-25",
    capabilities: { extensions: { "io.modelcontextprotocol/ui": { mimeTypes: ["text/html;profile=mcp-app"] } } },
    clientInfo: { name: "epic-publish-check", version: "1.0.0" }
  })
  assert(init.capabilities?.tools && init.capabilities?.resources, "Epic must expose tools and app resources.")
  send({ method: "notifications/initialized" })
  const workspace = "ui://epic/workspace/app.html"
  const { tools } = await request("tools/list")
  const open = tools.find(tool => tool.name === "workspace_open")
  assert.equal(open?._meta?.ui?.resourceUri, workspace)
  assert(open?._meta?.["openai/ui"]?.entrypoints?.some(entry => entry.type === "thread"),
    "Workspace must expose a native thread entrypoint.")
  for (const uri of [workspace, "ui://epic/index/app.html"]) {
    const { contents } = await request("resources/read", { uri })
    assert(contents.some(content => content.uri === uri && content.mimeType === "text/html;profile=mcp-app" && content.text),
      "Missing app HTML for " + uri)
    if (uri === workspace && transport.env?.EPIC_WORKSPACE_UI) {
      assert.equal(contents.find(content => content.uri === uri).text,
        readFileSync(transport.env.EPIC_WORKSPACE_UI, "utf8"), "Workspace must serve the configured UI build.")
    }
  }
  assert(["workspace", "setup"].includes((await call("workspace_open"))?.mode), "Workspace could not open.")
  assert(Array.isArray((await call("index_catalog"))?.workspaces), "Index could not read its catalog.")
  console.log("Verified stdio, Workspace and Index.")
} catch (error) {
  console.error("Epic verification failed. " + error.message)
  process.exitCode = 1
} finally {
  clearTimeout(deadline)
  lines.close()
  child.stdin.end()
  const shutdown = setTimeout(() => child.kill(), 2_000)
  await closed
  clearTimeout(shutdown)
}
