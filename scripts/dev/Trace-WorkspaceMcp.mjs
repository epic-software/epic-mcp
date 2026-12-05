import { spawn } from "node:child_process"
import { appendFileSync, readFileSync } from "node:fs"
import { isAbsolute, join, relative, resolve, sep } from "node:path"
import { createInterface } from "node:readline"
import { PassThrough } from "node:stream"

const [command, ...args] = process.argv.slice(2)
if (!command) throw new Error("Pass the Epic launch command and its arguments.")
const selection = args.length === 1 ? /^--current=([a-zA-Z0-9][a-zA-Z0-9_-]*)$/.exec(args[0]) : null
const useCurrentBuild = selection !== null
if (useCurrentBuild) {
  const artifacts = resolve(import.meta.dirname, "../../artifacts")
  const pointer = join(artifacts, "dev-tools", selection[1], "current.txt")
  const build = readFileSync(pointer, "utf8").trim()
  const directory = resolve(import.meta.dirname, "../..", build)
  const inside = relative(artifacts, directory)
  if (!inside || inside === ".." || inside.startsWith(".." + sep) || isAbsolute(inside)) {
    throw new Error("The Epic build pointer must select a directory under artifacts.")
  }
  args[0] = join(directory, "Epic.Mcp.Host.dll")
}
// Serve the view published with the selected tool catalog.
const workspaceUiPath = useCurrentBuild ? undefined : process.env.EPIC_WORKSPACE_UI
if (workspaceUiPath && !isAbsolute(workspaceUiPath)) throw new Error("EPIC_WORKSPACE_UI must be an absolute HTML path.")
const log = process.env.EPIC_UI_TRACE_LOG
const child = spawn(command, args, { stdio: ["pipe", "pipe", "inherit"], windowsHide: true })
const initializeIds = new Set()

function trace(event, fields = {}) {
  if (!log) return
  const record = { at: new Date().toISOString(), pid: process.pid, event, ...fields }
  try { appendFileSync(log, JSON.stringify(record) + "\r\n") }
  catch (error) { console.error("Epic UI trace could not write:", error.code) }
}

function forward(source, destination, inspect, transform) {
  const copy = new PassThrough()
  if (!transform) source.pipe(destination)
  source.pipe(copy)
  const lines = createInterface({ input: copy, crlfDelay: Infinity })
  lines.on("line", line => {
    let output = line
    try {
      const message = JSON.parse(line)
      inspect(message)
      if (transform) output = JSON.stringify(transform(message))
    } catch { /* The Epic transport handles invalid messages. */ }
    if (transform && !destination.write(output + "\n")) {
      source.pause()
      destination.once("drain", () => source.resume())
    }
  })
}

// The version segment is the hash of the built view, so match the Workspace view by shape, not by one build's value.
const workspaceViewUri = /^ui:\/\/epic\/workspace\/[^/]+\/app\.html$/

function replaceWorkspaceUi(message) {
  for (const content of message.result?.contents ?? []) {
    if (workspaceViewUri.test(content.uri) && content.mimeType === "text/html;profile=mcp-app") {
      content.text = readFileSync(workspaceUiPath, "utf8")
      // The override changes while its URI stays, so the host must not keep it as it keeps a built view.
      message.result.ttlMs = 0
      message.result.cacheScope = "private"
    }
  }
  return message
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
  } else if (method === "tools/call" && (params?.name?.startsWith("workspace_") ||
      params?.name === "workspace_create" || params?.name === "workspace_work_item_read")) {
    trace(method, { tool: params.name })
  }
})
forward(child.stdout, process.stdout, ({ id, result }) => {
  if (initializeIds.delete(id)) trace("initialized", { protocol: result?.protocolVersion })
}, workspaceUiPath === undefined ? undefined : replaceWorkspaceUi)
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
