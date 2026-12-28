import assert from "node:assert/strict"
import { execFileSync, spawn } from "node:child_process"
import { once } from "node:events"
import { createConnection } from "node:net"
import { delimiter, dirname, join } from "node:path"
import { createInterface } from "node:readline"
import { DatabaseSync } from "node:sqlite"

const [, , action, database, bin] = process.argv
const organization = "99b7162e-af26-46ca-90bf-1c4b4363538a"
const selected = "10000000-0000-0000-0000-000000000002"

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
  const windows = process.platform === "win32"
  const migrations = join(bin, "../current/Epic.Database.Migrations" + (windows ? ".exe" : ""))
  execFileSync(migrations, ["prepare", override])
  await launch(undefined, "workspace")
  await launch(override, "setup")
}

async function launch(override, mode) {
  const env = { ...process.env, PATH: bin + delimiter + process.env.PATH }
  env.EPIC_DASHBOARD_NO_BROWSER = "1"
  delete env.EPIC_DATABASE
  delete env.MCP_MODULES
  if (override) env.EPIC_DATABASE = override
  const windows = process.platform === "win32"
  const command = windows ? [process.env.ComSpec, "/d", "/c", "epic", "dashboard"] : ["epic", "dashboard"]
  // A headless browser opener can echo the private link to stderr.
  const child = spawn(command[0], command.slice(1), { env, cwd: dirname(database), stdio: ["ignore", "pipe", "ignore"] })
  const closed = once(child, "close")
  const signal = AbortSignal.timeout(60000)
  let url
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
    assert.equal(reportedDatabase, override ?? database)
    const response = await fetch(new URL("/launch", url), {
      method: "POST", signal, body: "{}",
      headers: { Origin: url.origin, "Content-Type": "application/json", "X-Epic-Bridge": url.hash.slice("#key=".length) },
    })
    assert.equal(response.status, 200)
    const entry = (await response.json()).structuredContent.workspaceEntry
    assert.equal(entry.mode, mode)
    if (!override) {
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
  // A pooled HTTP socket can reset after shutdown. Probe the listener with a new connection.
  const probe = createConnection({ host: url.hostname, port: Number(url.port) })
  try {
    await assert.rejects(once(probe, "connect"), { code: "ECONNREFUSED" })
  } finally {
    probe.destroy()
  }
}
