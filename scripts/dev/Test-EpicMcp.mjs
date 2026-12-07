import assert from "node:assert/strict"
import { spawn } from "node:child_process"
import { readFileSync } from "node:fs"
import { createInterface } from "node:readline"
import { pathToFileURL } from "node:url"

export async function verifyMcp({ command, args, cwd, env, verifyPackagedAssets = false }) {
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

  async function call(name, args = {}) {
    const result = await request("tools/call", { name, arguments: args })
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
    const retained = !verifyPackagedAssets && !byName.has("workspace_create")
    const createName = retained ? "create_workspace" : "workspace_create"
    const workItemName = retained ? "open_work_item" : "workspace_work_item_read"
    const reviewNames = retained ? ["findings_register", "flags_register", "workspace_findings_list"]
      : ["reviews_finding_register", "reviews_flag_register", "reviews_findings_list"]
    for (const name of ["workspace_open", createName, workItemName, "settings_pages_list", "settings_page_get",
      "settings_page_save", ...(reviewsEnabled ? reviewNames : []),
      ...(catalogEnabled ? ["workspace_catalog"] : []), ...(indexEnabled ? ["index_catalog"] : [])]) {
      assert(byName.has(name), "Missing packaged tool " + name)
    }
    const epicOpen = byName.get("epic_open")
    const workspaceOpen = byName.get("workspace_open")
    const workspace = (epicOpen ?? workspaceOpen)?._meta?.ui?.resourceUri
    assert(typeof workspace === "string" && workspace.startsWith("ui://"), "Missing packaged Epic app.")
    const isThreadEntrypoint = tool => tool?._meta?.["openai/ui"]?.entrypoints?.some(entry => entry.type === "thread")
    if (epicOpen) {
      assert.equal(epicOpen.title, "Open Epic")
      assert.deepEqual(tools.filter(isThreadEntrypoint).map(tool => tool.name), ["epic_open"])
    } else if (workspaceEnabled) {
      assert(isThreadEntrypoint(workspaceOpen), "Workspace must expose its legacy thread entrypoint.")
    }

    const create = byName.get(createName)
    assert.equal(create?._meta?.ui?.resourceUri, workspace)
    assert(create?._meta?.ui?.visibility?.includes("model"), "Workspace setup must be available to the agent.")
    if (!epicOpen && workspaceEnabled) assert(isThreadEntrypoint(create), "Workspace setup must expose its legacy thread entrypoint.")
    assert(init.instructions?.includes(createName) && init.instructions?.includes(workItemName),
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

    // Activation checks the selected build's advertised topology. Release smoke checks the current built assets.
    const indexOpen = byName.get("index_open")
    const indexApp = !verifyPackagedAssets && indexEnabled ? indexOpen?._meta?.ui?.resourceUri : undefined
    if (indexEnabled) {
      if (indexApp) {
        assert.equal(indexApp, "ui://epic/index/app.html", "The standalone Index app must own its resource.")
        if (!epicOpen) assert(isThreadEntrypoint(indexOpen), "Index must expose its thread entrypoint.")
      } else {
        if (retained) {
          assert.equal(indexOpen?._meta?.ui?.resourceUri, undefined, "Index opens through the shared Epic app.")
          assert.equal(indexOpen?._meta?.["openai/ui"], undefined, "Index has no second entry point.")
        } else {
          assert.equal(indexOpen, undefined, "Index opens through the shared Epic app.")
        }
        if (verifyPackagedAssets) assert(byName.has("index_sources"), "Missing packaged tool index_sources.")
      }
      for (const tool of tools.filter(tool => tool.name.startsWith("index_") && tool.name !== "index_open")) {
        assert.equal(tool._meta?.ui?.resourceUri, undefined, tool.name + " must return data without opening Index.")
        assert.equal(tool._meta?.["openai/outputTemplate"], undefined, tool.name + " must not attach a UI template.")
        assert.equal(tool._meta?.["openai/ui"], undefined, tool.name + " must not be a native entrypoint.")
      }
      for (const name of ["index_create", "index_folder_create", "index_upload", retained ? "index_dossier_edit" : "index_dossier_draft_read", "index_dossier_upload"]) {
        assert.deepEqual(byName.get(name)?._meta?.ui?.visibility, ["model", "app"],
          name + " must be available directly to the agent and the open app.")
      }
    }

    const listed = await request("resources/list")
    const appResources = indexApp ? [workspace, indexApp] : [workspace]
    const diagramResources = indexApp ? ["epic://workspace/mermaid.js", "epic://index/mermaid.js"] : ["epic://workspace/mermaid.js"]
    assert.deepEqual(listed.resources.filter(item => item.uri.startsWith("ui://")).map(item => item.uri).sort(), [...appResources].sort())
    assert.deepEqual(listed.resources.filter(item => item.uri.endsWith("/mermaid.js")).map(item => item.uri).sort(), [...diagramResources].sort())
    for (const uri of appResources) {
      const { contents } = await request("resources/read", { uri })
      const appHtml = contents.find(content => content.uri === uri && content.mimeType === "text/html;profile=mcp-app")?.text
      assert(appHtml, "Missing app HTML for " + uri)
      if (verifyPackagedAssets) {
        const markup = appHtml.replace(/<script\b[^>]*>[\s\S]*?<\/script>/gi, "")
        assert(Array.from(markup.matchAll(/<style\b[^>]*>([\s\S]*?)<\/style>/gi)).some(([, css]) =>
          /\.min-h-dvh\s*\{[^}]*\bmin-height\s*:\s*100dvh\b/.test(css)), "Missing Epic shell layout styles for " + uri)
      }
      if (uri === workspace && env.EPIC_WORKSPACE_UI) {
        assert.equal(contents.find(content => content.uri === uri).text,
          readFileSync(env.EPIC_WORKSPACE_UI, "utf8"), "Epic must serve the configured UI build.")
      }
    }
    if (verifyPackagedAssets) {
      for (const uri of diagramResources) {
        const { contents } = await request("resources/read", { uri })
        assert(contents.some(content => content.uri === uri && content.mimeType === "text/javascript" && content.text),
          "Missing Mermaid renderer for " + uri)
      }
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
      if (indexOpen) assert.equal((await call("index_open"))?.opened, Boolean(indexApp))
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
    console.log("Verified stdio and registered views: " + expectedViews.join(", ") + ".")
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
