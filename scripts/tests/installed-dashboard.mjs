import assert from "node:assert/strict"
import { execFileSync, spawn, spawnSync } from "node:child_process"
import { once } from "node:events"
import { readFileSync, unlinkSync, writeFileSync } from "node:fs"
import { request } from "node:http"
import { createConnection } from "node:net"
import { delimiter, dirname, join } from "node:path"
import { createInterface } from "node:readline"
import { DatabaseSync } from "node:sqlite"
import { setTimeout as delay } from "node:timers/promises"

const [, , action, database, bin] = process.argv
const organization = "99b7162e-af26-46ca-90bf-1c4b4363538a"
const selected = "10000000-0000-0000-0000-000000000002"

const windows = process.platform === "win32"
const command = windows ? [process.env.ComSpec, "/d", "/c", "epic"] : ["epic"]
const cwd = dirname(database)

if (action === "seed") {
  const db = new DatabaseSync(database)
  try {
    const add = db.prepare("INSERT INTO Workspaces (WorkspaceId, OrganizationId, Code, Name) VALUES (?, ?, ?, ?)")
    add.run("10000000-0000-0000-0000-000000000001", organization, "FIRST", "First")
    add.run(selected, organization, "SECOND", "Second")
    db.prepare("INSERT INTO WorkspaceRecentSelections (OrganizationId, Authority, WorkspaceId) VALUES (?, '', ?)").run(organization, selected)
  } finally {
    db.close()
  }
} else {
  assert.equal(action, "launch")
  const override = join(dirname(database), "override.db")
  const migrations = join(bin, "../current/Epic.Database.Migrations" + (windows ? ".exe" : ""))
  execFileSync(migrations, ["prepare", override])
  const env = { ...process.env, PATH: bin + delimiter + process.env.PATH, EPIC_DASHBOARD_NO_BROWSER: "1" }
  delete env.DOTNET_ROOT
  delete env.DOTNET_ROOT_X64
  delete env.DOTNET_ROOT_ARM64
  delete env.EPIC_DATABASE
  delete env.MCP_MODULES

  function run(...args) {
    const result = spawnSync(command[0], [...command.slice(1), ...args], { env, cwd, encoding: "utf8", timeout: 15000 })
    if (result.error) throw result.error
    return result
  }
  for (const args of [["--help"], ["dashboard", "--help"], ["dashbord"], ["dashboard", "extra"]]) {
    const result = run(...args)
    assert.equal(result.status, args.includes("--help") ? 0 : 2)
    assert.match(result.stdout, /Usage: epic dashboard/)
  }

  const settings = join(cwd, "appsettings.json")
  writeFileSync(settings, '{"AllowedHosts":"localhost;backend.example.org"}')
  await launch(env, database, "workspace")

  const record = join(bin, "../current/DATABASE")
  const original = readFileSync(record)
  try {
    unlinkSync(record)
    for (const contents of [undefined, "", "relative.db", database + "\nextra"]) {
      if (contents !== undefined) writeFileSync(record, contents)
      const result = run("dashboard")
      assert.equal(result.status, 1)
      assert.match(result.stderr, /Restore .*DATABASE.*EPIC_DATABASE/)
    }
    writeFileSync(settings, "{")
    await launch({ ...env, EPIC_DATABASE: override }, override, "setup")
  } finally {
    writeFileSync(record, original)
  }
}

async function launch(env, expectedDatabase, mode) {
  // A headless browser opener can echo the private link to stderr.
  const child = spawn(command[0], [...command.slice(1), "dashboard"], { env, cwd, stdio: ["ignore", "pipe", "ignore"] })
  const closed = once(child, "close")
  const signal = AbortSignal.timeout(60000)
  let url, view
  try {
    let reportedDatabase
    const output = createInterface({ input: child.stdout, signal })
    for await (const line of output) {
      if (line.startsWith("Database: ")) reportedDatabase = line.slice("Database: ".length)
      if (line.startsWith("Epic dashboard: ")) {
        url = new URL(line.slice("Epic dashboard: ".length))
        break
      }
    }
    assert(url, "Installed dashboard did not start")
    assert.equal(reportedDatabase, expectedDatabase)
    const shell = await fetch(url, { signal })
    assert.equal(shell.status, 200)
    const html = await shell.text()
    view = new URL(html.match(/data-view-url="([^"]+)"/)[1])
    assert.notEqual(view.port, url.port)
    const frame = await fetch(view, { signal })
    assert.equal(frame.status, 200)
    await frame.body.cancel()
    const key = url.hash.slice("#key=".length)
    const headers = { Origin: url.origin, "Content-Type": "application/json", "X-Epic-Bridge": key }
    if (mode === "workspace") {
      const missing = await fetch(new URL("/launch", url), { method: "POST", signal, body: "{}", headers: { Origin: url.origin, "Content-Type": "application/json" } })
      assert.equal(missing.status, 403)
      for (const invalid of ["", "wrong", key.slice(1)]) {
        const denied = await fetch(new URL("/launch", url), {
          method: "POST", signal, body: "{}", headers: { ...headers, "X-Epic-Bridge": invalid },
        })
        assert.equal(denied.status, 403)
      }
      for (const invalid of [{ Host: "foreign.example" }, { Origin: "https://foreign.example" }, { "Content-Type": "application/x-www-form-urlencoded" }]) {
        const post = request(new URL("/launch", url), { method: "POST", signal, headers: { ...headers, ...invalid } })
        post.end("{}")
        const [denied] = await once(post, "response")
        denied.resume()
        assert.equal(denied.statusCode, 403)
      }
      const tool = await fetch(new URL("/tool", url), {
        method: "POST", signal, headers, body: JSON.stringify({ name: "reviews_flag_register" }),
      })
      assert.equal(tool.status, 404)
    }
    const response = await fetch(new URL("/launch", url), {
      method: "POST", signal, body: "{}",
      headers,
    })
    assert.equal(response.status, 200)
    const entry = (await response.json()).structuredContent.workspaceEntry
    assert.equal(entry.mode, mode)
    if (mode === "workspace") {
      assert.equal(entry.workspace.id, selected)
      assert.equal(entry.selectionSource, "recent")
    }
  } finally {
    if (child.exitCode === null) {
      if (windows) {
        const taskkill = join(process.env.SystemRoot, "System32", "taskkill.exe")
        execFileSync(taskkill, ["/PID", String(child.pid), "/T", "/F"])
      } else {
        child.kill("SIGINT")
      }
    }
    await closed
  }
  await Promise.all([waitForShutdown(url), waitForShutdown(view)])
}

async function waitForShutdown({ hostname, port }) {
  // Windows can briefly accept connections after the launcher exits.
  const signal = AbortSignal.timeout(3000)
  while (true) {
    const probe = createConnection({ host: hostname, port: Number(port), signal })
    try {
      await once(probe, "connect")
    } catch (error) {
      if (error.code === "ECONNREFUSED") return
      throw error
    } finally {
      probe.destroy()
    }
    await delay(25, undefined, { signal })
  }
}
