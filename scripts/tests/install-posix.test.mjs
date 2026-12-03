import assert from "node:assert/strict"
import { createHash } from "node:crypto"
import { spawnSync } from "node:child_process"
import { cpSync, existsSync, mkdirSync, mkdtempSync, readFileSync, readdirSync, rmSync, writeFileSync } from "node:fs"
import { tmpdir } from "node:os"
import { dirname, join, resolve } from "node:path"
import { DatabaseSync } from "node:sqlite"

const writeText = (path, text) => writeFileSync(path, text.replace(/\r\n|\r|\n/g, "\r\n"))
const hash = path => createHash("sha256").update(readFileSync(path)).digest("hex")
if (process.argv[2] === "--curl") {
  const state = JSON.parse(readFileSync(join(process.env.EPIC_FIXTURE_ROOT, "state.json"), "utf8"))
  const args = process.argv.slice(3)
  const output = args[args.indexOf("-o") + 1]
  const url = args.find(arg => arg.startsWith("https:"))
  if (url.endsWith("/releases/latest")) {
    if (state.stableTransportError) process.exit(7)
    const status = state.stableStatus ?? 200
    if (args.includes("-w")) process.stdout.write(String(status))
    if (status !== 200) process.exit(args.some(arg => arg.startsWith("-") && arg.includes("f")) ? 22 : 0)
    writeText(output, JSON.stringify({ draft: false, prerelease: false, tag_name: state.version }))
  } else if (url.includes("api.github.com")) {
    const releases = url.endsWith("page=1")
      ? Array.from({ length: 100 }, (_, i) => ({ draft: false, prerelease: true, tag_name: `v0.0.3-beta.${i + 1}` }))
      : [{ draft: false, prerelease: true, tag_name: "v0.0.3-beta.101" }, { draft: false, prerelease: true, tag_name: "v0.0.3-beta.99" },
        { draft: true, prerelease: true, tag_name: "v0.0.9-beta.100" }, { draft: false, prerelease: false, tag_name: "v0.0.8-beta.100" }]
    writeText(output, JSON.stringify(releases))
  } else if (url.endsWith(".sha256")) writeText(output, state.hash)
  else cpSync(state.bundle, output)
  process.exit(0)
}

const packageRoot = resolve(process.argv[2])
const repository = resolve(import.meta.dirname, "../..")
const root = mkdtempSync(join(tmpdir(), "epic-installer-"))
const shell = process.env.EPIC_TEST_SHELL ?? (process.platform === "win32" ? "C:/Program Files/Git/bin/bash.exe" : "/bin/sh")
const posix = path => process.platform === "win32" ? path.replaceAll("\\", "/").replace(/^([A-Za-z]):/, (_, drive) => "/" + drive.toLowerCase()) : path
const quote = text => "'" + text.replaceAll("'", "'\"'\"'") + "'"
const fixture = join(root, "fixture")
const database = join(root, "data's $directory", "epic.db")
const localData = join(root, "local data's $directory")
const base = join(localData, "epic-mcp")
const current = join(base, "current")
const bundle = join(root, "bundle.tar.gz")
const state = { version: "v0.0.1", bundle, hash: "" }
const env = { ...process.env, EPIC_FIXTURE_ROOT: root, HOME: posix(root), XDG_DATA_HOME: posix(localData), EPIC_DATABASE: posix(database),
  CODEX_HOME: posix(join(root, ".codex")), JUNIE_HOME: posix(join(root, ".junie")), CLAUDE_CONFIG_DIR: posix(root) }
const installer = readFileSync(join(repository, "scripts/install.sh"), "utf8").replaceAll("\r", "")

function run(extra = {}, expected, args = []) {
  writeText(join(root, "state.json"), JSON.stringify(state))
  const command = `
    ${process.env.EPIC_TEST_PYTHON ? `python3() { ${quote(posix(process.env.EPIC_TEST_PYTHON))} "$@"; }` : ""}
    curl() { ${quote(posix(process.execPath))} ${quote(posix(import.meta.filename))} --curl "$@"; }
    uname() { if [ "$1" = -s ]; then echo Linux; else echo x86_64; fi; }
    codex() { echo 'Unexpected Codex invocation' >&2; exit 1; }
    claude() { echo 'Unexpected Claude Code invocation' >&2; exit 1; }
    junie() { echo 'Unexpected Junie invocation' >&2; exit 1; }
    mv() { if [ "\${FAIL_ACTIVATION:-0}" = 1 ] && [ "\${1##*/}" = contents ]; then echo 'Injected activation failure' >&2; return 1; fi; command mv "$@"; }
    ${installer}
  `
  const result = spawnSync(shell, ["-c", command, "install.sh", ...args], { cwd: root, env: { ...env, ...extra }, encoding: "utf8", timeout: 120_000, windowsHide: true })
  const output = result.stdout + result.stderr
  if (expected) {
    assert.notEqual(result.status, 0, output)
    assert.match(output, expected)
  } else assert.equal(result.status, 0, output)
  return output
}

function checkClientSetup() {
  const claudeConfig = join(root, ".claude.json")
  const junieConfig = join(root, ".junie", "mcp", "mcp.json")
  const codexConfig = join(root, ".codex", "config.toml")
  const existingServers = '{"mcpServers":{"epic":{"command":"old-epic"},"other":{"command":"keep-me"}}}'
  const configs = [[claudeConfig, existingServers], [junieConfig, existingServers], [codexConfig, '[mcp_servers.other]\ncommand = "keep-me"']]
  for (const [config, contents] of configs) {
    mkdirSync(dirname(config), { recursive: true })
    writeFileSync(config, contents)
  }

  const host = posix(join(current, "Epic.Mcp.Host"))
  const modules = "reviews,index,workspace-catalog"
  const codex = run()
  assert(codex.includes(`Register with Codex: codex mcp add epic --env "EPIC_DATABASE=${posix(database)}" --env MCP_MODULES=${modules} -- "${host}"`))
  assert.equal(run({}, undefined, ["--client", "codex"]), codex)
  run({}, /--client needs codex, claude, or junie/, ["--client", "unknown"])
  run({}, /--client needs codex, claude, or junie/, ["--client"])

  const claude = run({}, undefined, ["--client", "claude"])
  assert.match(claude, /Already installed/)
  assert.doesNotMatch(claude, /Register with Codex/)
  assert.equal(run({}, undefined, ["--client", "claude"]), claude)
  const command = claude.split(/\r?\n/).find(line => line.startsWith("claude mcp add"))
  assert(command, claude)
  const registration = spawnSync(shell, ["-c", `claude() { printf '%s\\n' "$@"; }\n${command}`], { cwd: root, env, encoding: "utf8" })
  assert.equal(registration.status, 0, registration.stderr)
  assert.deepEqual(registration.stdout.trimEnd().split(/\r?\n/),
    ["mcp", "add", "--scope", "user", "--transport", "stdio", "epic", "--env", `EPIC_DATABASE=${posix(database)}`, "--env", `MCP_MODULES=${modules}`, "--", host])

  const junie = run({}, undefined, ["--client", "junie"])
  assert.match(junie, /Already installed/)
  assert.doesNotMatch(junie, /Register with Codex/)
  assert.equal(run({}, undefined, ["--client", "junie"]), junie)
  const json = junie.slice(junie.indexOf("{"), junie.lastIndexOf("}") + 1)
  assert.deepEqual(JSON.parse(json), { mcpServers: { epic: { command: host, args: [], env: { EPIC_DATABASE: posix(database), MCP_MODULES: modules } } } })
  for (const [config, contents] of configs) assert.equal(readFileSync(config, "utf8"), contents)
}
function preserved(previousHash) {
  assert.equal(hash(database), previousHash)
  assert.equal(readFileSync(join(current, "marker"), "utf8").trim(), "previous")
  assert.equal(existsSync(join(base, ".install-lock")), false)
}
function archive() {
  const result = spawnSync(shell, ["-c", `tar -czf ${quote(posix(bundle))} -C ${quote(posix(fixture))} .`], { encoding: "utf8", windowsHide: true })
  assert.equal(result.status, 0, result.stderr)
  state.hash = hash(bundle)
}

try {
  cpSync(packageRoot, fixture, { recursive: true })
  if (process.platform === "win32") {
    cpSync(join(fixture, "Epic.Mcp.Host.exe"), join(fixture, "Epic.Mcp.Host"))
    cpSync(join(fixture, "Epic.Database.Migrations.exe"), join(fixture, "Epic.Database.Migrations"))
    writeText(join(fixture, "libe_sqlite3.so"), "fixture native marker\n")
  }
  archive()
  run({ EPIC_DATABASE: posix(join(current, "epic.db")) }, /outside the epic-mcp installation directory/)
  run()
  assert.equal(readFileSync(join(current, "VERSION"), "utf8").trim(), state.version)
  assert(existsSync(database))
  checkClientSetup()
  const alternate = join(root, "alternate.db")
  writeText(alternate, "not a database\n")
  run({ EPIC_DATABASE: posix(alternate) }, /not a database/)
  writeText(join(current, "marker"), "previous\n")
  const previousHash = hash(database)
  state.version = "v0.0.2"
  const validHash = state.hash
  state.hash = "incorrect"
  run({}, /Checksum verification failed/)
  preserved(previousHash)
  state.hash = validHash
  const module = join(fixture, "Epic.Modules.Reviews.dll")
  rmSync(module)
  archive()
  run({}, /Invalid release bundle/)
  preserved(previousHash)
  cpSync(join(packageRoot, "Epic.Modules.Reviews.dll"), module)
  archive()
  run({ FAIL_ACTIVATION: "1" }, /Injected activation failure/)
  preserved(previousHash)
  mkdirSync(join(base, ".install-lock"))
  run({}, /Another installation is active/)
  rmSync(join(base, ".install-lock"), { recursive: true })
  const corrupt = join(root, "corrupt.db")
  writeText(corrupt, "not a database\n")
  run({ EPIC_DATABASE: posix(corrupt) }, /not a database/)
  preserved(previousHash)
  const future = join(root, "future.db")
  cpSync(database, future)
  const futureDatabase = new DatabaseSync(future)
  futureDatabase.exec("INSERT INTO __EFMigrationsHistory VALUES ('99999999999999_Future', '11.0.0')")
  futureDatabase.close()
  const futureHash = hash(future)
  run({ EPIC_DATABASE: posix(future) }, /schema|migration/i)
  assert.equal(hash(future), futureHash)
  preserved(previousHash)
  run()
  assert.equal(readFileSync(join(current, "VERSION"), "utf8").trim(), state.version)
  const backups = readdirSync(dirname(database)).filter(file => file.startsWith("epic.db.previous-"))
  assert.equal(backups.length, 1)
  assert.equal(hash(join(dirname(database), backups[0])), previousHash)
  run({}, undefined, ["--beta"])
  assert.equal(readFileSync(join(current, "VERSION"), "utf8").trim(), "v0.0.3-beta.101")
  run({}, undefined, ["--version", "main-45-1"])
  assert.equal(readFileSync(join(current, "VERSION"), "utf8").trim(), "main-45-1")
  run({}, /mutually exclusive/, ["--beta", "--version", "v0.0.1"])
  state.stableStatus = 404
  run({}, /No stable release is available/)
  state.stableStatus = 503
  assert.doesNotMatch(run({}, /GitHub HTTP 503/), /opt in/)
  state.stableTransportError = true
  assert.doesNotMatch(run({}, /Could not reach GitHub/), /opt in/)
  assert.equal(readFileSync(join(current, "VERSION"), "utf8").trim(), "main-45-1")
  console.log("Passed POSIX installer: release selection, setup, client registration output and config preservation, no-op, checksum, incomplete package, activation rollback, install lock, corrupt database, update and retained backup.")
} finally {
  assert.equal(dirname(root), resolve(tmpdir()))
  assert.match(root.split(/[\\/]/).at(-1), /^epic-installer-/)
  rmSync(root, { recursive: true, force: true })
}
