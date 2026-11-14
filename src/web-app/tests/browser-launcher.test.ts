import assert from "node:assert/strict"
import { request, type IncomingHttpHeaders } from "node:http"
import { test } from "node:test"

import { startMcpApp } from "../../../scripts/browser/start-mcp-app.mjs"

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
  async callTool({ name }: { name: string }) {
    return { structuredContent: { name } }
  }
}

class FakeTransport {
  stderr = { pipe() {} }
}

async function fakeRolldown() {
  return { async generate() { return { output: [{ type: "chunk", code: "" }] } }, async close() {} }
}

function send(url: string, options: { method?: string; headers?: Record<string, string>; body?: string } = {}) {
  return new Promise<{ status: number; headers: IncomingHttpHeaders; body: string }>((resolve, reject) => {
    const outgoing = request(url, { method: options.method ?? "GET", headers: options.headers, agent: false }, response => {
      let body = ""
      response.setEncoding("utf8")
      response.on("data", chunk => { body += chunk })
      response.on("end", () => resolve({ status: response.statusCode ?? 0, headers: response.headers, body }))
    })
    outgoing.on("error", reject)
    outgoing.end(options.body)
  })
}

test("the browser launcher gives its bridge token only to the keyed link it printed", async () => {
  delete process.env.EPIC_BROWSER_PORT
  const launch = await startMcpApp({ publishedHost: "Epic.Mcp.Host.dll", title: "Epic test", modules: "workspace", launchTool: "app_open",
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
    assert.deepEqual(JSON.parse(accepted.body), { structuredContent: { name: "app_tool" } })
  } finally {
    await launch.stop()
  }
})
