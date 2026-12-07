import assert from "node:assert/strict"
import { test } from "node:test"
import { verifyMcp } from "../dev/Test-EpicMcp.mjs"

// Run the same stdio probe for current release packages and a retained Index build.
function fixture(legacy, layout, sources, retained) {
  const app = "ui://epic/workspace/app.html"
  const index = "ui://epic/index/app.html"
  const views = ["index", "workspace"]
  const create = retained ? "create_workspace" : "workspace_create"
  const workItem = retained ? "open_work_item" : "workspace_work_item_read"
  const draft = retained ? "index_dossier_edit" : "index_dossier_draft_read"
  const indexOpen = legacy ? { name: "index_open", _meta: { ui: { resourceUri: index } } } : retained ? { name: "index_open" } : undefined
  const tools = [
    { name: "epic_open", title: "Open Epic", _meta: { ui: { resourceUri: app }, "openai/ui": { entrypoints: [{ type: "thread" }] } } },
    { name: "workspace_open", _meta: { ui: { resourceUri: app } } },
    { name: create, _meta: { ui: { resourceUri: app, visibility: ["model"] } } },
    ...[workItem, "settings_pages_list", "settings_page_get", "settings_page_save", "index_catalog"].map(name => ({ name })),
    ...(sources ? [{ name: "index_sources" }] : []),
    ...["index_create", "index_folder_create", "index_upload", draft, "index_dossier_upload"].map(name =>
      ({ name, _meta: { ui: { visibility: ["model", "app"] } } })),
    ...(indexOpen ? [indexOpen] : []),
  ]
  const resources = [app, "epic://workspace/mermaid.js", ...(legacy ? [index, "epic://index/mermaid.js"] : [])].map(uri => ({ uri }))
  const handlers = {
    initialize: () => ({ capabilities: { tools: {}, resources: {} }, instructions: [create, workItem].join(" ") }),
    "tools/list": () => ({ tools }),
    "resources/list": () => ({ resources }),
    "resources/read": ({ uri }) => ({ contents: [{ uri, ...(uri.startsWith("ui://")
      ? { mimeType: "text/html;profile=mcp-app", text: '<main class="min-h-dvh"></main>' + (layout
        ? '<style>.min-h-dvh{min-height:100dvh}</style>'
        : '<script>const text = "<style>.min-h-dvh{min-height:100dvh}</style>"</script>') }
      : { mimeType: "text/javascript", text: "export {}" }) }] }),
    "tools/call": ({ name, arguments: args }) => ({ structuredContent: name === "epic_open"
      ? { enabledModules: views, module: args.module, workspaceEntry: { mode: "workspace" } }
      : name === "index_open" ? { opened: legacy } : { workspaces: [] } }),
  }
  return import("node:readline").then(({ createInterface }) => {
    const input = createInterface({ input: process.stdin })
    input.on("line", line => {
      const { id, method, params } = JSON.parse(line)
      if (id !== undefined) process.stdout.write(JSON.stringify({ jsonrpc: "2.0", id, result: handlers[method](params) }) + "\n")
    })
  })
}

function verify({ legacy, release, layout = true, sources = !legacy }) {
  return verifyMcp({
    command: process.execPath,
    args: ["--input-type=module", "-e", `await (${fixture.toString()})(${legacy}, ${layout}, ${sources}, ${!release})`],
    env: { MCP_MODULES: "workspace,index" },
    verifyPackagedAssets: release,
  })
}

test("development activation accepts a retained build with standalone Index resources", async () => {
  await verify({ legacy: true, release: false })
})

test("development activation accepts a retained shared app from before scoped Index sources", async () => {
  await verify({ legacy: false, release: false, sources: false })
})

test("release smoke requires the shared Index app", async () => {
  await verify({ legacy: false, release: true })
  await assert.rejects(verify({ legacy: true, release: true }), /Index opens through the shared Epic app/)
  await assert.rejects(verify({ legacy: false, release: true, sources: false }), /Missing packaged tool index_sources/)
})

test("release smoke requires a compiled layout rule", async () => {
  await assert.rejects(verify({ legacy: false, release: true, layout: false }), /Missing Epic shell layout styles/)
})
