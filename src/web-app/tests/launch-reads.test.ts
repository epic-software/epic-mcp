import assert from "node:assert/strict"
import { test } from "node:test"
import { hostViewKey } from "../src/tools/host-view.ts"
import { launchAnswersKey } from "../src/tools/launch-answers.ts"
import { createToolClient, type ToolResult } from "../src/tools/tool-client.ts"
import { provideLaunchReads } from "../src/shell/launch-reads.ts"
import { hostReadsOf } from "../src/features/index/host-reads.ts"

// A launch decides where the reads of the page come from: the host's view surface for the connected indexes, the
// answers of the launch, or the client's tool calls. Each source is told apart by the catalog it gives.

type Sent = { name: string; arguments?: Record<string, unknown> }
const hostView = { origin: "https://host.example", ticket: "ticket_0123456789-abcdefghij", expiresAt: "2999-01-01T00:00:00Z" }
const catalog = (name: string) => ({ workspaces: [{ id: name, code: name, name }], indexes: [] })
const passThrough = (value: unknown) => value

/** A client bridge that records each call it runs and answers it with the catalog named "bridge". */
function bridge({ serverTools }: { serverTools: boolean }) {
  const sent: Sent[] = []
  return {
    sent,
    getHostCapabilities: () => serverTools ? { serverTools: {} } : {},
    async callServerTool(params: Sent): Promise<ToolResult> {
      sent.push(params)
      return { content: [], structuredContent: catalog("bridge") }
    },
  }
}

/** A view surface that answers the catalog with the catalog named "host" and records each request. */
function viewSurface() {
  const requests: string[] = []
  return {
    requests,
    async fetch(url: string) {
      requests.push(url)
      return new Response(JSON.stringify({ ...catalog("host"), next: null }), { status: 200 })
    },
  }
}

const answers = {
  [launchAnswersKey]: { readAt: "2026-12-15T10:00:00+00:00", answers: [
    { tool: "index_catalog", arguments: { storage: "connected" }, result: { content: [], structuredContent: catalog("answers") } },
    { tool: "index_catalog", arguments: { storage: "local" }, result: { content: [], structuredContent: catalog("local answers") } },
  ] },
}
const workspaceName = (value: unknown) => (value as ReturnType<typeof catalog>).workspaces[0].name

test("a client without server tools reads the connected catalog from the host before the launch answers", async () => {
  const client = bridge({ serverTools: false })
  const surface = viewSurface()
  provideLaunchReads(client, { ...answers, [hostViewKey]: hostView }, { fetch: surface.fetch })

  const read = await createToolClient(client).call("index_catalog", { storage: "connected" }, passThrough)

  assert.equal(workspaceName(read), "host")
  assert.deepEqual(client.sent, [])
})

test("a client without server tools reads the local catalog from the launch answers when the host reads are provided", async () => {
  const client = bridge({ serverTools: false })
  const surface = viewSurface()
  provideLaunchReads(client, { ...answers, [hostViewKey]: hostView }, { fetch: surface.fetch })

  const read = await createToolClient(client).call("index_catalog", { storage: "local" }, passThrough)

  assert.equal(workspaceName(read), "local answers")
  assert.deepEqual(surface.requests, [])
})

test("a read that neither the host reads nor the launch answers take goes to the client", async () => {
  const client = bridge({ serverTools: false })
  const surface = viewSurface()
  provideLaunchReads(client, { ...answers, [hostViewKey]: hostView }, { fetch: surface.fetch })

  await createToolClient(client).call("workspace_catalog", {}, passThrough)

  assert.deepEqual(client.sent, [{ name: "workspace_catalog", arguments: {} }])
  assert.deepEqual(surface.requests, [])
})

test("a client without server tools and without a host view reads the connected catalog from the launch answers", async () => {
  const client = bridge({ serverTools: false })
  const launch = provideLaunchReads(client, answers, { fetch: viewSurface().fetch })

  const read = await createToolClient(client).call("index_catalog", { storage: "connected" }, passThrough)

  assert.equal(workspaceName(read), "answers")
  assert.deepEqual(launch, { answersReadAt: "2026-12-15T10:00:00+00:00", readsHost: false })
})

test("a client without server tools and with a host view reports that it reads the host", () => {
  const launch = provideLaunchReads(bridge({ serverTools: false }), { [hostViewKey]: hostView }, { fetch: viewSurface().fetch })

  assert.deepEqual(launch, { answersReadAt: undefined, readsHost: true })
})

test("a client with server tools never reads from the host, even when the launch carries a host view", async () => {
  const client = bridge({ serverTools: true })
  const surface = viewSurface()
  const launch = provideLaunchReads(client, { ...answers, [hostViewKey]: hostView }, { fetch: surface.fetch })

  const read = await createToolClient(client).call("index_catalog", { storage: "connected" }, passThrough)

  assert.equal(workspaceName(read), "bridge")
  assert.deepEqual(surface.requests, [])
  assert.deepEqual(launch, { answersReadAt: undefined, readsHost: false })
  assert.equal(hostReadsOf(client), undefined)
})

test("a later launch without a host view withdraws the host reads of the launch before it", async () => {
  const client = bridge({ serverTools: false })
  const surface = viewSurface()
  provideLaunchReads(client, { [hostViewKey]: hostView }, { fetch: surface.fetch })
  provideLaunchReads(client, answers, { fetch: surface.fetch })

  const read = await createToolClient(client).call("index_catalog", { storage: "connected" }, passThrough)

  assert.equal(workspaceName(read), "answers")
  assert.deepEqual(surface.requests, [])
  assert.equal(hostReadsOf(client), undefined)
})

test("a launch with an invalid host view reads as a launch without one", async () => {
  const client = bridge({ serverTools: false })
  const surface = viewSurface()
  const launch = provideLaunchReads(client, { ...answers, [hostViewKey]: { ...hostView, origin: "http://host.example" } }, { fetch: surface.fetch })

  await createToolClient(client).call("index_catalog", { storage: "connected" }, passThrough)

  assert.deepEqual(surface.requests, [])
  assert.equal(launch.readsHost, false)
})

test("a later launch with a new host view reads again after the host refused the ticket of the launch before", async () => {
  const client = bridge({ serverTools: false })
  const requests: string[] = []
  let refuse = true
  const fetch = async (url: string) => {
    requests.push(url)
    return refuse ? new Response(null, { status: 401 })
      : new Response(JSON.stringify({ ...catalog("host"), next: null }), { status: 200 })
  }
  provideLaunchReads(client, { [hostViewKey]: hostView }, { fetch })
  await assert.rejects(createToolClient(client).call("index_catalog", { storage: "connected" }, passThrough), { code: "EPICVIEW401" })
  refuse = false

  provideLaunchReads(client, { [hostViewKey]: { ...hostView, ticket: "second_ticket_0123456789" } }, { fetch })
  const read = await createToolClient(client).call("index_catalog", { storage: "connected" }, passThrough)

  assert.equal(workspaceName(read), "host")
  assert.equal(requests.length, 2)
})
test("a launch replayed long after its ticket expired reads nothing from the host", async () => {
  const client = bridge({ serverTools: false })
  const surface = viewSurface()
  provideLaunchReads(client, { [hostViewKey]: { ...hostView, expiresAt: "2020-01-01T00:00:00Z" } }, { fetch: surface.fetch })

  await assert.rejects(createToolClient(client).call("index_catalog", { storage: "connected" }, passThrough),
    { code: "EPICVIEW401", message: "Epic's access to the host has ended. Ask in the chat to open Epic again." })
  assert.deepEqual(surface.requests, [])
  assert.deepEqual(client.sent, [])
})