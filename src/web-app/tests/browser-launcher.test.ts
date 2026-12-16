import assert from "node:assert/strict"
import { once } from "node:events"
import { mkdtemp, rm, rmdir, unlink, writeFile } from "node:fs/promises"
import { request, type IncomingHttpHeaders } from "node:http"
import { tmpdir } from "node:os"
import { join } from "node:path"
import { test } from "node:test"

import { startMcpApp } from "../../../scripts/browser/start-mcp-app.mts"

const viewUri = "ui://epic/app"

class FakeClient {
  async connect() {}
  async close() {}
  async listTools() {
    return { tools: [
      { name: "app_open", _meta: { ui: { resourceUri: viewUri } } },
      { name: "app_tool", _meta: { ui: { visibility: ["app"] } } },
    ] }
  }
  async readResource() {
    return { contents: [{ uri: viewUri, mimeType: "text/html;profile=mcp-app", text: "<p>view</p>" }] }
  }
  async callTool({ name, arguments: args = {} }: { name: string; arguments?: Record<string, unknown> }) {
    return { structuredContent: { name, arguments: args } }
  }
}

class FakeTransport {
  stderr = { pipe() {} }
}

async function fakeRolldown() {
  return { async generate() { return { output: [{ type: "chunk", code: "" }] } }, async close() {} }
}

function send(url: string, options: { method?: string; headers?: Record<string, string>; body?: string; signal?: AbortSignal } = {}) {
  return new Promise<{ status: number; headers: IncomingHttpHeaders; body: string }>((resolve, reject) => {
    const outgoing = request(url, {
      method: options.method ?? "GET", headers: options.headers, agent: false, signal: options.signal ?? AbortSignal.timeout(5_000),
    }, response => {
      let body = ""
      response.setEncoding("utf8")
      response.on("data", chunk => { body += chunk })
      response.on("end", () => resolve({ status: response.statusCode ?? 0, headers: response.headers, body }))
    })
    outgoing.on("error", reject)
    outgoing.end(options.body)
  })
}

test("the browser launcher rejects a missing UI override before starting the host", async () => {
  const directory = await mkdtemp(join(tmpdir(), "epic-launcher-"))
  const uiPath = join(directory, "workspace.html")
  let hostConstructions = 0
  class UnstartedClient extends FakeClient {
    constructor() {
      super()
      hostConstructions++
      throw new Error("The host must not start")
    }
  }
  try {
    await assert.rejects(startMcpApp({ publishedHost: "Epic.Mcp.Host.dll", title: "Epic test", modules: "workspace",
      launcher: { name: "app_open" }, uiPath, Client: UnstartedClient, StdioClientTransport: FakeTransport,
      rolldown: fakeRolldown, bridgeEntry: import.meta.url }), failure => {
      assert.ok(failure instanceof Error)
      assert.match(failure.message, /UI override/)
      const cause = failure.cause as NodeJS.ErrnoException
      assert.equal(cause.code, "ENOENT")
      assert.equal(cause.path, uiPath)
      return true
    })
    assert.equal(hostConstructions, 0)
  } finally { await rmdir(directory) }
})

async function withUiOverride(run: (uiPath: string, viewUrl: string) => Promise<void>) {
  const directory = await mkdtemp(join(tmpdir(), "epic-launcher-"))
  const uiPath = join(directory, "workspace.html")
  try {
    await writeFile(uiPath, "<p>Checkout HTML override</p>\r\n", "utf8")
    const launch = await startMcpApp({ publishedHost: "Epic.Mcp.Host.dll", title: "Epic test", modules: "workspace",
      launcher: { name: "app_open" }, uiPath, Client: FakeClient, StdioClientTransport: FakeTransport,
      rolldown: fakeRolldown, bridgeEntry: import.meta.url })
    try {
      const host = await send(launch.url)
      const viewUrl = /data-view-url="([^"]+)"/.exec(host.body)?.[1]
      assert.ok(viewUrl)
      await run(uiPath, viewUrl)
    } finally { await launch.stop() }
  } finally {
    await rm(uiPath, { force: true })
    await rmdir(directory)
  }
}

test("the browser launcher serves a rebuilt HTML override on reload", async () => {
  await withUiOverride(async (uiPath, viewUrl) => {
    assert.equal((await send(viewUrl)).body, "<p>Checkout HTML override</p>\r\n")
    const rebuilt = "<p>Rebuilt HTML override</p>\r\n"
    await writeFile(uiPath, rebuilt, "utf8")

    const response = await send(viewUrl)

    assert.equal(response.status, 200)
    assert.equal(response.headers["content-type"], "text/html; charset=utf-8")
    assert.equal(response.body, rebuilt)
    assert.equal(response.headers["cache-control"], "no-store")
  })
})

test("the browser launcher reports an override temporarily missing during a rebuild", async () => {
  await withUiOverride(async (uiPath, viewUrl) => {
    await unlink(uiPath)

    const response = await send(viewUrl)

    assert.equal(response.status, 503)
    assert.equal(response.headers["content-type"], "text/plain; charset=utf-8")
    assert.equal(response.body, "The UI override is temporarily unavailable.")
    await writeFile(uiPath, "<p>Completed rebuild</p>", "utf8")
    assert.equal((await send(viewUrl)).body, "<p>Completed rebuild</p>")
  })
})

test("stopping the browser launcher releases its signal handlers", async () => {
  const before = [process.listenerCount("SIGINT"), process.listenerCount("SIGTERM")]

  await withUiOverride(async () => {})

  assert.deepEqual([process.listenerCount("SIGINT"), process.listenerCount("SIGTERM")], before)
})

test("the browser launcher gives its bridge token only to the keyed link it printed", async () => {
  delete process.env.EPIC_BROWSER_PORT
  const launch = await startMcpApp({ publishedHost: "Epic.Mcp.Host.dll", title: "Epic test", modules: "workspace", launcher: { name: "app_open" },
    Client: FakeClient, StdioClientTransport: FakeTransport, rolldown: fakeRolldown, bridgeEntry: import.meta.url })
  try {
    const origin = new URL(launch.url).origin
    const key = new URL(launch.url).searchParams.get("key")
    assert.ok(key)

    for (const address of [origin + "/", origin + "/?key=", origin + "/?key=" + "A".repeat(key.length), origin + "/?other=" + key]) {
      const refused = await send(address)
      assert.equal(refused.status, 403, address)
      assert.doesNotMatch(refused.body, /bridge-token/)
    }

    const page = await send(launch.url)
    assert.equal(page.status, 200)
    assert.equal(page.headers["referrer-policy"], "no-referrer")
    const token = /data-bridge-token="([^"]+)"/.exec(page.body)?.[1]
    assert.ok(token)
    assert.ok(!launch.url.includes(token))

    const call = { method: "POST", body: JSON.stringify({ name: "app_tool", arguments: {} }) }
    const headers = { Origin: origin, "Content-Type": "application/json" }
    assert.equal((await send(origin + "/tool", { ...call, headers })).status, 403)
    assert.equal((await send(origin + "/tool", { ...call, headers: { ...headers, "X-Epic-Bridge": key } })).status, 403)
    const accepted = await send(origin + "/tool", { ...call, headers: { ...headers, "X-Epic-Bridge": token } })
    assert.equal(accepted.status, 200)
    assert.deepEqual(JSON.parse(accepted.body), { structuredContent: { name: "app_tool", arguments: {} } })
  } finally {
    await launch.stop()
  }
})

for (const name of ["backlog_read", "backlog_change"]) {
  const effect = name === "backlog_read" ? "cancels the read" : "preserves the write"
  test(`disconnecting during ${name} ${effect} and leaves the launcher usable`, { timeout: 10_000 }, async () => {
    let dispatch!: (signal?: AbortSignal) => void
    const dispatched = new Promise<AbortSignal | undefined>(resolve => { dispatch = resolve })
    let release!: () => void
    const held = new Promise<void>(resolve => { release = resolve })
    class HeldClient extends FakeClient {
      async listTools() {
        const { tools } = await super.listTools()
        return { tools: [...tools, ...["backlog_read", "backlog_change"].map(tool => ({
          name: tool, annotations: { readOnlyHint: tool === "backlog_read" }, _meta: { ui: { visibility: ["app"] } },
        }))] }
      }
      async callTool(call: Parameters<FakeClient["callTool"]>[0], options?: { signal?: AbortSignal }) {
        if (call.arguments?.workspaceId === "first") {
          dispatch(options?.signal)
          await held
        }
        options?.signal?.throwIfAborted()
        return super.callTool(call)
      }
    }

    const launch = await startMcpApp({ publishedHost: "Epic.Mcp.Host.dll", title: "Backlog", modules: "backlog", launcher: { name: "app_open" },
      Client: HeldClient, StdioClientTransport: FakeTransport, rolldown: fakeRolldown, bridgeEntry: import.meta.url })
    const controller = new AbortController()
    try {
      const origin = new URL(launch.url).origin
      const { body } = await send(launch.url)
      const reads = /data-reads="([^"]+)"/.exec(body)?.[1]
      assert.ok(reads)
      assert.deepEqual(JSON.parse(decodeURIComponent(reads)), ["backlog_read"])
      const token = /data-bridge-token="([^"]+)"/.exec(body)?.[1]
      assert.ok(token)
      const headers = { Origin: origin, "Content-Type": "application/json", "X-Epic-Bridge": token }
      const toolUrl = `${origin}/tool`
      const pending = send(toolUrl, { method: "POST", headers, signal: controller.signal,
        body: JSON.stringify({ name, arguments: { workspaceId: "first" } }) })

      // Close the browser request only once the MCP call has started, while its answer is still pending.
      const signal = await Promise.race([dispatched, pending.then(() => assert.fail("Expected a held tool call"))])
      const cancelled = name === "backlog_read" && signal && once(signal, "abort", { signal: AbortSignal.timeout(5_000) })
      controller.abort()
      await assert.rejects(pending, { name: "AbortError" })
      if (name === "backlog_read") {
        assert.ok(cancelled, "The launcher must pass a cancellation signal to the read")
        await cancelled
      } else {
        assert.equal(signal, undefined, "A disconnected browser cannot cancel an in-flight write")
      }

      const next = await send(toolUrl, { method: "POST", headers,
        body: JSON.stringify({ name: "backlog_read", arguments: { workspaceId: "second" } }) })
      assert.equal(next.status, 200)
      assert.equal(JSON.parse(next.body).structuredContent.arguments.workspaceId, "second")
    } finally {
      release()
      await launch.stop()
    }
  })
}

for (const module of ["workspace", "index"]) {
    test("the browser launcher opens " + module + " through epic_open", async () => {
      const legacyName = module + "_open"
      const legacyArguments = module === "workspace" ? { context: { projectKey: "test-project" } } : {}
      const selectedUri = "ui://epic/unified"
      class PackagedClient extends FakeClient {
        async listTools() {
          return { tools: [
            { name: legacyName, _meta: { ui: { resourceUri: "ui://epic/legacy" } } },
            { name: "epic_open", _meta: { ui: { resourceUri: selectedUri } } },
          ] }
        }
        async readResource({ uri }: { uri: string } = { uri: viewUri }) {
          assert.equal(uri, selectedUri)
          return { contents: [{ uri, mimeType: "text/html;profile=mcp-app", text: "<p>view</p>" }] }
        }
      }
      const launch = await startMcpApp({ publishedHost: "Epic.Mcp.Host.dll", title: "Epic test", modules: module,
        launcher: { name: "epic_open", arguments: { module, ...legacyArguments } },
        Client: PackagedClient, StdioClientTransport: FakeTransport, rolldown: fakeRolldown, bridgeEntry: import.meta.url })
      try {
        const origin = new URL(launch.url).origin
        const page = await send(launch.url)
        const token = /data-bridge-token="([^"]+)"/.exec(page.body)?.[1]
        assert.ok(token)
        const result = await send(origin + "/launch", { method: "POST", body: "{}", headers: {
          Origin: origin, "Content-Type": "application/json", "X-Epic-Bridge": token,
        } })
        assert.equal(result.status, 200)
        assert.deepEqual(JSON.parse(result.body), { structuredContent: {
          name: "epic_open", arguments: { module, ...legacyArguments },
        } })
      } finally { await launch.stop() }
    })
}


for (const restriction of [undefined, "", "11111111-1111-1111-1111-111111111111",
  "11111111-1111-1111-1111-111111111111,22222222-2222-2222-2222-222222222222"]) {
  test("the browser launcher preserves provider credentials and workspace policy " + JSON.stringify(restriction), async () => {
    const values: Record<string, string | undefined> = {
      EPIC_DATABASE: "/test/epic.db", MCP_ALLOWED_ACTIONS: "workspace.read", MCP_ALLOWED_WORKSPACES: restriction,
      EPIC_ADO_PAT: "synthetic-ado-token", EPIC_GITHUB_TOKEN: "synthetic-github-token",
      OPENAI_API_KEY: "synthetic-model-key", EPIC_REVIEW_MODEL: "test-model", EPIC_HOSTED_URL: "https://epic.invalid",
      EPIC_REVIEW_CODEX: restriction === "" ? "/example/codex" : undefined,
      EPIC_PROVIDER_CREDENTIAL_SCOPES: "11111111-1111-1111-1111-111111111111=https://github.com",
    }
    const previous = Object.fromEntries(Object.keys(values).map(key => [key, process.env[key]]))
    let environment: Record<string, string> = {}
    class CapturedTransport extends FakeTransport {
      constructor(options: { env: Record<string, string> }) { super(); environment = { ...options.env } }
    }
    for (const [key, value] of Object.entries(values)) {
      if (value === undefined) delete process.env[key]
      else process.env[key] = value
    }
    try {
      for (const modules of ["workspace", "workspace,reviews"]) {
        const launch = await startMcpApp({ publishedHost: "Epic.Mcp.Host.dll", title: "Environment test", modules,
          launcher: { name: "app_open" }, Client: FakeClient, StdioClientTransport: CapturedTransport,
          rolldown: fakeRolldown, bridgeEntry: import.meta.url })
        try {
          const expected = { ...values }
          if (modules === "workspace") {
            delete expected.OPENAI_API_KEY
            delete expected.EPIC_REVIEW_MODEL
            delete expected.EPIC_REVIEW_CODEX
          } else if (expected.EPIC_REVIEW_CODEX) {
            delete expected.OPENAI_API_KEY
          }
          assert.deepEqual(environment, Object.fromEntries(Object.entries({ MCP_MODULES: modules, ...expected })
            .filter(([, value]) => value !== undefined)))
        } finally { await launch.stop() }
      }
    } finally {
      for (const [key, value] of Object.entries(previous)) {
        if (value === undefined) delete process.env[key]
        else process.env[key] = value
      }
    }
  })
}
