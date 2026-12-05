import assert from "node:assert/strict"
import { spawn } from "node:child_process"
import { readFileSync } from "node:fs"
import { createInterface } from "node:readline"
import { pathToFileURL } from "node:url"

// The revision that opens a session with initialize, and the revision that sends its version and capabilities with every request.
const handshakeRevision = "2025-11-25"
const perRequestRevision = "2026-07-28"
const clientInfo = { name: "epic-publish-check", version: "1.0.0" }
const clientCapabilities = { extensions: { "io.modelcontextprotocol/ui": { mimeTypes: ["text/html;profile=mcp-app"] } } }

export async function verifyMcp(options) {
  // A session opened with initialize stays on that revision, so each revision is checked against its own host process.
  let views = []
  for (const protocolVersion of [handshakeRevision, perRequestRevision]) {
    views = await verifyRevision({ ...options, protocolVersion })
  }
  console.log("Verified stdio on " + handshakeRevision + " and " + perRequestRevision + " and registered views: " + views.join(", ") + ".")
}

async function verifyRevision({ command, args, cwd, env, verifyPackagedAssets = false, protocolVersion }) {
  const perRequest = protocolVersion === perRequestRevision
  const child = spawn(command, args, {
    cwd,
    env,
    stdio: ["pipe", "pipe", "pipe"],
    windowsHide: true
  })
  const closed = new Promise(resolve => child.once("close", resolve))
  let diagnostics = ""
  child.stderr.on("data", chunk => { diagnostics = (diagnostics + chunk.toString()).slice(-16_384) })
  let failure
  child.on("error", error => { failure = error.message })
  child.stdin.on("error", error => { failure ??= error.message })
  const deadline = setTimeout(() => {
    failure = "Epic did not respond within 30 seconds on " + protocolVersion + "."
    child.kill()
  }, 30_000)
  const lines = createInterface({ input: child.stdout, crlfDelay: Infinity })
  const responses = lines[Symbol.asyncIterator]()
  let nextId = 0

  function send(message) {
    child.stdin.write(JSON.stringify({ jsonrpc: "2.0", ...message }) + "\n")
  }

  // Without a session, every request states the revision, what the client can do and who it is.
  const requestMeta = {
    "io.modelcontextprotocol/protocolVersion": protocolVersion,
    "io.modelcontextprotocol/clientCapabilities": clientCapabilities,
    "io.modelcontextprotocol/clientInfo": clientInfo,
  }

  async function request(method, params) {
    const id = ++nextId
    send({ id, method, params: perRequest ? { ...params, _meta: requestMeta } : params })
    while (true) {
      const { value, done } = await responses.next()
      if (done) throw new Error(failure ?? "Epic closed stdio before replying to " + method)
      const message = JSON.parse(value)
      if (message.id !== id) continue
      if (message.error) throw new Error(method + " failed on " + protocolVersion + ". " + message.error.message)
      if (perRequest) {
        assert.equal(message.result?._meta?.["io.modelcontextprotocol/serverInfo"]?.name, "epic",
          method + " must name the server in its result on " + protocolVersion + ".")
      }
      return message.result
    }
  }

  // Returns what the server says about itself, whichever way the revision asks for it.
  async function connect() {
    if (perRequest) {
      const discovered = await request("server/discover")
      assert(discovered.supportedVersions?.includes(protocolVersion), "Epic must support " + protocolVersion + ".")
      return discovered
    }
    const initialized = await request("initialize", { protocolVersion, capabilities: clientCapabilities, clientInfo })
    assert.equal(initialized.protocolVersion, protocolVersion, "Epic must accept the " + protocolVersion + " handshake.")
    assert.equal(initialized.serverInfo?.name, "epic", "Epic must name itself in the handshake.")
    send({ method: "notifications/initialized" })
    return initialized
  }

  async function call(name, args = {}) {
    const result = await request("tools/call", { name, arguments: args })
    assert(!result.isError, name + " returned a tool error.")
    return result.structuredContent
  }

  try {
    const server = await connect()
    assert(server.capabilities?.tools && server.capabilities?.resources, "Epic must expose tools and app resources.")
    const selected = new Set((env.MCP_MODULES ?? "workspace").split(",").map(module => module.trim()))
    const reviewsEnabled = selected.has("reviews")
    const indexEnabled = selected.has("index")
    const catalogEnabled = selected.has("workspace-catalog")
    const designerEnabled = selected.has("designer")
    const workspaceEnabled = selected.has("workspace") || reviewsEnabled
    const expectedViews = [
      ...(designerEnabled ? ["designer"] : []),
      ...(indexEnabled ? ["index"] : []),
      ...(workspaceEnabled ? ["workspace"] : []),
    ]
    assert(expectedViews.length, "The registration must select an Epic app view.")

    const { tools } = await request("tools/list")
    const byName = new Map(tools.map(tool => [tool.name, tool]))
    // Each view URI carries the hash of its built content. Sixteen zeros mark a build that never hashed its view.
    const isContentUri = (uri, view) => typeof uri === "string" && uri !== "ui://epic/" + view + "/0000000000000000/app.html" &&
      new RegExp("^ui://epic/" + view + "/[0-9a-f]{16}/app\\.html$").test(uri)
    const index = byName.get("index_open")?._meta?.ui?.resourceUri
    for (const name of ["workspace_open", "create_workspace", "open_work_item", "settings_pages_list", "settings_page_get",
      "settings_page_save", ...(reviewsEnabled ? ["findings_register", "flags_register", "workspace_findings_list"] : []),
      ...(catalogEnabled ? ["workspace_catalog"] : []), ...(indexEnabled ? ["index_open", "index_catalog", "index_sources"] : [])]) {
      assert(byName.has(name), "Missing packaged tool " + name)
    }
    const epicOpen = byName.get("epic_open")
    const workspaceOpen = byName.get("workspace_open")
    const workspace = (epicOpen ?? workspaceOpen)?._meta?.ui?.resourceUri
    assert(isContentUri(workspace, "workspace"), "Missing packaged Epic app, or its URI does not name the built view.")
    const isThreadEntrypoint = tool => tool?._meta?.["openai/ui"]?.entrypoints?.some(entry => entry.type === "thread")
    if (epicOpen) {
      assert.equal(epicOpen.title, "Open Epic")
      assert.deepEqual(tools.filter(isThreadEntrypoint).map(tool => tool.name), ["epic_open"])
    } else if (workspaceEnabled) {
      assert(isThreadEntrypoint(workspaceOpen), "Workspace must expose its legacy thread entrypoint.")
    }

    const create = byName.get("create_workspace")
    assert.equal(create?._meta?.ui?.resourceUri, workspace)
    assert(create?._meta?.ui?.visibility?.includes("model"), "Workspace setup must be available to the agent.")
    if (!epicOpen && workspaceEnabled) assert(isThreadEntrypoint(create), "Workspace setup must expose its legacy thread entrypoint.")
    assert(server.instructions?.includes("create_workspace") && server.instructions?.includes("open_work_item"),
      "Epic must advertise its agent tool selection instructions.")

    if (designerEnabled) {
      assert(epicOpen, "Designer must use the shared Epic launcher.")
      for (const name of ["designer_workspace_list", "designer_domain_list", "designer_scenario_list", "designer_scenario_save",
        "designer_flow_read", "designer_flow_save", "designer_scenario_trace", "designer_implementation_update_read"]) {
        assert(byName.get(name)?._meta?.ui?.visibility?.includes("app"), name + " must be available to the open Designer app.")
      }
    }

    if (reviewsEnabled) {
      for (const name of ["reviews_catalog", "reviews_pull_request_review", "reviews_pull_request_detail"]) {
        const ui = byName.get(name)?._meta?.ui
        assert.equal(ui?.resourceUri, workspace, name + " must belong to the Workspace view.")
        assert.deepEqual(ui.visibility, ["model", "app"], name + " visibility must match its module ownership.")
      }
    }

    if (indexEnabled) {
      const indexOpen = byName.get("index_open")
      assert(isContentUri(index, "index"), "The Index app URI must name the built view.")
      if (epicOpen) {
        assert.equal(indexOpen?._meta?.["openai/ui"], undefined, "Legacy Index clients can still call index_open.")
      } else {
        assert(isThreadEntrypoint(indexOpen), "Index must expose its legacy thread entrypoint.")
      }
      for (const tool of tools.filter(tool => tool.name.startsWith("index_") && tool.name !== "index_open")) {
        assert.equal(tool._meta?.ui?.resourceUri, undefined, tool.name + " must return data without opening Index.")
        assert.equal(tool._meta?.["openai/outputTemplate"], undefined, tool.name + " must not attach a UI template.")
        assert.equal(tool._meta?.["openai/ui"], undefined, tool.name + " must not be a native entrypoint.")
      }
      for (const name of ["index_create", "index_folder_create", "index_upload", "index_dossier_edit", "index_dossier_upload"]) {
        assert.deepEqual(byName.get(name)?._meta?.ui?.visibility, ["model", "app"],
          name + " must be available directly to the agent and the open app.")
      }
    }

    for (const uri of [workspace, ...(indexEnabled ? [index] : [])]) {
      const { contents } = await request("resources/read", { uri })
      const appHtml = contents.find(content => content.uri === uri && content.mimeType === "text/html;profile=mcp-app")?.text
      assert(appHtml, "Missing app HTML for " + uri)
      if (verifyPackagedAssets) {
        // AppLayout owns this utility. It must be compiled into both standalone views.
        assert(appHtml.includes(String.raw`.flex-\[1_1_100\%\]`), "Missing shared layout styles for " + uri)
      }
      if (uri === workspace && env.EPIC_WORKSPACE_UI) {
        assert.equal(contents.find(content => content.uri === uri).text,
          readFileSync(env.EPIC_WORKSPACE_UI, "utf8"), "Epic must serve the configured UI build.")
      }
    }
    if (verifyPackagedAssets) {
      // Workspace serves the one renderer for every view.
      const uri = "epic://workspace/mermaid.js"
      const { contents } = await request("resources/read", { uri })
      assert(contents.some(content => content.uri === uri && content.mimeType === "text/javascript" && content.text),
        "Missing Mermaid renderer.")
    }
    for (const module of expectedViews) {
      if (!epicOpen) continue
      const entry = await call("epic_open", { module })
      assert.deepEqual([...entry.enabledModules].sort(), expectedViews, "Epic must offer the registered app views.")
      assert.equal(entry.module, module)
      if (module === "workspace") {
        assert(["workspace", "setup"].includes(entry.workspaceEntry?.mode), "Workspace could not open.")
      }
    }
    if (!epicOpen && workspaceEnabled) {
      assert(["workspace", "setup"].includes((await call("workspace_open"))?.mode), "Workspace could not open.")
    }

    let workspaces = []
    if (catalogEnabled) {
      ({ workspaces } = await call("workspace_catalog"))
      assert(Array.isArray(workspaces), "Workspace could not read its catalog.")
    }
    if (designerEnabled) {
      const designer = await call("designer_workspace_list")
      assert(Array.isArray(designer.workspaces), "Designer could not read its workspaces.")
      if (designer.workspaces[0]) {
        const owner = designer.workspaces[0].id
        const { domains } = await call("designer_domain_list", { workspaceId: owner })
        assert(Array.isArray(domains) && domains.every(domain => domain.workspaceId === owner),
          "Designer must list definitions only for their owning workspace.")
        if (domains[0]) {
          const { scenarios } = await call("designer_scenario_list", { workspaceId: owner, domainId: domains[0].id })
          assert(Array.isArray(scenarios), "Designer could not read the scenarios for its context.")
        }
      }
    }
    if (indexEnabled) {
      assert.equal((await call("index_open"))?.opened, true)
      assert(Array.isArray((await call("index_catalog"))?.workspaces), "Index could not read its catalog.")
    }
    if (reviewsEnabled) {
      const workspaceId = workspaces[0]?.id ?? "00000000-0000-0000-0000-000000000000"
      const identity = { repository: { provider: "test", organization: "team", nativeRepositoryId: "repo" }, reference: "external:review/42" }
      for (const name of ["reviews_pull_request_review", "reviews_pull_request_detail"]) {
        assert(byName.get(name)?.inputSchema?.required?.includes("identity"),
          name + " must require the complete provider identity.")
        const result = await request("tools/call", {
          name, arguments: { workspaceId, repositoryId: "00000000-0000-0000-0000-000000000001", identity }
        })
        assert(result.isError && result.content?.some(block =>
          block.type === "text" && block.text === "The repository is not registered in this workspace."),
        name + " must bind an opaque identity and reject an unknown checkout before accessing the provider.")
      }
    }
    return expectedViews
  } catch (error) {
    throw new Error(error.message + (diagnostics ? "\n" + diagnostics : ""), { cause: error })
  } finally {
    clearTimeout(deadline)
    lines.close()
    child.stdin.end()
    const shutdown = setTimeout(() => child.kill(), 2_000)
    await closed
    clearTimeout(shutdown)
  }
}

if (process.argv[1] && import.meta.url === pathToFileURL(process.argv[1]).href) {
  const { transport } = JSON.parse(readFileSync(0, "utf8").trim())
  const [host] = process.argv.slice(2)
  const env = { ...process.env, ...transport.env }
  if (transport.args[2].startsWith("--current=")) delete env.EPIC_WORKSPACE_UI
  try {
    await verifyMcp({ command: transport.command, args: [...transport.args.slice(0, 2), host], cwd: transport.cwd, env })
  } catch (error) {
    console.error("Epic verification failed. " + error.message)
    process.exitCode = 1
  }
}
