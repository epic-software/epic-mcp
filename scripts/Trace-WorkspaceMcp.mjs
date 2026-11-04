import { spawn } from "node:child_process"
import { appendFileSync } from "node:fs"
import { createInterface } from "node:readline"
import { PassThrough } from "node:stream"

const [command, ...args] = process.argv.slice(2)
if (!command) throw new Error("Pass the Epic launch command and its arguments.")
const log = process.env.EPIC_UI_TRACE_LOG
const child = spawn(command, args, { stdio: ["pipe", "pipe", "inherit"], windowsHide: true })
const initializeIds = new Set()

function trace(event, fields = {}) {
  if (!log) return
  const record = { at: new Date().toISOString(), pid: process.pid, event, ...fields }
  try { appendFileSync(log, JSON.stringify(record) + "\r\n") }
  catch (error) { console.error("Epic UI trace could not write:", error.code) }
}

function forward(source, destination, inspect) {
  const copy = new PassThrough()
  source.pipe(destination)
  source.pipe(copy)
  const lines = createInterface({ input: copy, crlfDelay: Infinity })
  lines.on("line", line => {
    try { inspect(JSON.parse(line)) } catch { /* The Epic transport handles invalid messages. */ }
  })
}

forward(process.stdin, child.stdin, ({ method, params, id }) => {
  if (method === "initialize") {
    initializeIds.add(id)
    trace(method, { protocol: params?.protocolVersion, client: params?.clientInfo,
      ui: params?.capabilities?.extensions?.["io.modelcontextprotocol/ui"] ?? null })
  } else if (method === "resources/read") {
    trace(method, { uri: params?.uri })
  } else if (method === "tools/list") {
    trace(method)
  } else if (method === "tools/call" && params?.name?.startsWith("workspace_")) {
    trace(method, { tool: params.name })
  }
})
forward(child.stdout, process.stdout, ({ id, result }) => {
  if (initializeIds.delete(id)) trace("initialized", { protocol: result?.protocolVersion })
})
child.stdin.on("error", error => {
  if (error.code !== "EPIPE") console.error(error.message)
})
child.on("error", error => {
  console.error(error.message)
  process.stdin.destroy()
  process.exitCode = 1
})
child.on("exit", code => {
  process.stdin.destroy()
  process.exitCode = code ?? 1
})
for (const signal of ["SIGINT", "SIGTERM"]) process.once(signal, () => child.kill())
