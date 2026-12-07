import assert from "node:assert/strict"
import { createHash } from "node:crypto"
import { spawnSync } from "node:child_process"
import { chmodSync, cpSync, existsSync, mkdirSync, mkdtempSync, readFileSync, readdirSync, rmSync, statSync, symlinkSync, writeFileSync } from "node:fs"
import { tmpdir } from "node:os"
import { dirname, join, resolve } from "node:path"
import { DatabaseSync } from "node:sqlite"

const writeText = (path, text) => writeFileSync(path, text.replace(/\r\n|\r|\n/g, "\r\n"))
const hash = path => createHash("sha256").update(readFileSync(path)).digest("hex")
const sourceCommit = "a".repeat(40)
if (process.argv[2] === "--gh") {
  const state = JSON.parse(readFileSync(join(process.env.EPIC_FIXTURE_ROOT, "state.json"), "utf8"))
  const args = process.argv.slice(3)
  const origin = "epic-software/epic-mcp"
  assert.equal(process.env.FIXTURE_VERIFY_PROVENANCE, "1", "An ordinary install must not call gh")
  if (args[0] === "api") {
    assert.deepEqual(args, ["api", "--hostname", "github.com", `repos/${origin}/commits/tags/${state.version}`, "--jq", ".sha"])
    console.log(process.env.INVALID_TAG_COMMIT === "1" ? "not-a-commit" : sourceCommit)
  } else {
    assert.equal(process.env.GH_HOST, "github.com")
    assert.equal(hash(args[2]), state.hash)
    assert.deepEqual(args, ["attestation", "verify", args[2], "--repo", origin,
      "--signer-workflow", `${origin}/.github/workflows/beta-release.yml`, "--source-ref", "refs/heads/main",
      "--source-digest", sourceCommit, "--deny-self-hosted-runners"])
    process.exit(process.env.FAIL_PROVENANCE === "1" ? 1 : 0)
  }
  process.exit(0)
}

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
  } else if (url.endsWith(".sha256")) {
    // Releases now hold the sha256sum line (#101); older ones, like the main-* tags, hold a bare hash.
    const asset = url.split("/").at(-1).slice(0, -".sha256".length)
    writeFileSync(output, url.includes("/download/main-") ? state.hash : `${state.hash}  ${asset}\n`)
  } else cpSync(state.bundle, output)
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
    gh() { ${quote(posix(process.execPath))} ${quote(posix(import.meta.filename))} --gh "$@"; }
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
  assert(codex.includes(`codex mcp add epic --env ${quote(`EPIC_DATABASE=${posix(database)}`)} --env MCP_MODULES=${modules} -- ${quote(host)}`))
  assert.equal(run({}, undefined, ["--client", "codex"]), codex)
  run({}, /--client needs codex, claude, junie, or skip/, ["--client", "unknown"])
  run({}, /--client needs codex, claude, junie, or skip/, ["--client"])
  assert.match(run({}, undefined, ["--client", "skip"]), /Client setup skipped/)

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

function checkClientMenu() {
  const bin = join(root, "bin")
  mkdirSync(bin)
  const installerPath = join(root, "install.sh")
  writeFileSync(installerPath, installer)
  const codexArgs = join(root, "codex-args")
  const claudeArgs = join(root, "claude-args")
  const junieConfig = join(root, ".junie", "mcp", "mcp.json")
  const project = join(root, "project")
  const projectConfig = join(project, ".junie", "mcp", "mcp.json")
  mkdirSync(dirname(projectConfig), { recursive: true })
  const projectContents = '{"mcpServers":{"project-server":{"command":"keep-me"}}}'
  writeFileSync(projectConfig, projectContents)
  const menuEnv = { ...env, CI: "", PATH: `${bin}:/usr/bin:/bin`, JUNIE_HOME: "", JUNIE_CONFIG_LOCATION: "",
    JUNIE_MCP_DEFAULT_LOCATIONS: "", JUNIE_MCP_LOCATIONS: "" }
  const options = { cwd: project, env: menuEnv, encoding: "utf8", timeout: 10_000 }

  writeFileSync(join(bin, "codex"), `#!/bin/sh
case "$1 $2 $3" in
  'mcp get epic')
    [ -z "$EPIC_GET_FAIL" ] || { echo 'Could not load config' >&2; exit 1; }
    [ ! -f ${quote(codexArgs)} ] || exit 0
    echo "Error: No MCP server named 'epic' found." >&2
    exit 1 ;;
  'mcp add epic') printf '%s\\n' "$@" > ${quote(codexArgs)} ;;
  *) exit 2 ;;
esac
`, { mode: 0o700 })
  writeFileSync(join(bin, "claude"), `#!/bin/sh
[ "$1 $2" = 'mcp add' ] || exit 2
[ ! -f ${quote(claudeArgs)} ] || { echo 'MCP server epic already exists in user config' >&2; exit 1; }
printf '%s\\n' "$@" > ${quote(claudeArgs)}
`, { mode: 0o700 })

  function terminal(input, args = "", extra = {}) {
    const command = `/bin/sh ${quote(installerPath)} --version ${state.version} ${args}`
    const result = spawnSync("script", ["-qec", command, "/dev/null"], { ...options, input, env: { ...menuEnv, ...extra } })
    assert.equal(result.status, 0, result.error?.message ?? (result.stdout + result.stderr))
    return result.stdout.replaceAll("\r", "")
  }

  const menu = terminal("9\n\n")
  assert.match(menu, /1\) Codex \(CLI detected/)
  assert.match(menu, /2\) Claude Code \(CLI detected/)
  assert.match(menu, /3\) JetBrains Junie \(CLI unavailable/)
  assert.match(menu, /Enter 1, 2, 3, or 4[\s\S]*Client setup skipped/)
  assert.match(terminal("3\n"), /Manual standalone IDE setup/)
  assert.doesNotMatch(terminal("1\n", "", { CI: "true" }), /Choose an Epic MCP client/)
  assert.match(terminal("1\n", "--client skip"), /Client setup skipped/)
  assert.match(terminal("1\n", "--client claude"), /^claude mcp add /m)
  const piped = spawnSync(shell, ["-s", "--", "--version", state.version], { ...options, input: installer })
  assert.equal(piped.status, 0, piped.error?.message ?? piped.stderr)
  assert.match(piped.stdout, /^codex mcp add /m)
  assert.doesNotMatch(piped.stdout, /Choose an Epic MCP client/)
  assert.equal(existsSync(codexArgs), false)
  assert.equal(existsSync(claudeArgs), false)

  assert.match(terminal("1\n", "", { EPIC_GET_FAIL: "1" }), /^codex mcp add /m)
  assert.equal(existsSync(codexArgs), false)
  terminal("1\n")
  const host = join(current, "Epic.Mcp.Host")
  const epicArgs = ["--env", `EPIC_DATABASE=${database}`, "--env", "MCP_MODULES=reviews,index,workspace-catalog", "--", host].join("\n") + "\n"
  assert.equal(readFileSync(codexArgs, "utf8"), `mcp\nadd\nepic\n${epicArgs}`)
  writeFileSync(codexArgs, "existing Codex registration")
  assert.match(terminal("1\n"), /Codex already has an epic entry/)
  assert.equal(readFileSync(codexArgs, "utf8"), "existing Codex registration")

  terminal("2\n")
  const registeredClaude = readFileSync(claudeArgs, "utf8")
  assert.equal(registeredClaude, `mcp\nadd\n--scope\nuser\n--transport\nstdio\nepic\n${epicArgs}`)
  assert.match(terminal("2\n"), /already exists in user config/)
  assert.equal(readFileSync(claudeArgs, "utf8"), registeredClaude)

  writeFileSync(join(bin, "junie"), "#!/bin/sh\nexit 99\n", { mode: 0o700 })
  const junieSettings = join(root, ".junie", "config.json")
  const defaultSettings = '{"mcp-default-locations":true,"mcp-locations":[]}'
  writeFileSync(junieSettings, defaultSettings)
  const before = { setting: { date: "2026-12-03T10:00:00Z" }, mcpServers: { other: { command: "keep-me" } } }
  writeFileSync(junieConfig, JSON.stringify(before))
  assert.match(terminal("3\n"), /Registered Epic with Junie CLI/)
  const merged = readFileSync(junieConfig, "utf8")
  assert.deepEqual(JSON.parse(merged), { ...before, mcpServers: { ...before.mcpServers,
    epic: { command: host, args: [], env: { EPIC_DATABASE: database, MCP_MODULES: "reviews,index,workspace-catalog" } } } })
  assert.equal(readFileSync(junieSettings, "utf8"), defaultSettings)
  assert.match(terminal("3\n"), /Junie already has an epic entry/)
  assert.equal(readFileSync(junieConfig, "utf8"), merged)
  for (const contents of ['{"mcpServers":{"epic":{"command":"old-epic"}}}', '{invalid', '{"mcpServers":[]}', '{"mcpServers":{},"mcpServers":{}}']) {
    writeFileSync(junieConfig, contents)
    assert.match(terminal("3\n"), /Manual Junie CLI setup/)
    assert.equal(readFileSync(junieConfig, "utf8"), contents)
  }
  rmSync(junieConfig)
  assert.match(terminal("3\n"), /Registered Epic with Junie CLI/)
  assert.equal(JSON.parse(readFileSync(junieConfig, "utf8")).mcpServers.epic.command, host)
  rmSync(junieConfig)
  symlinkSync(projectConfig, junieConfig)
  assert.match(terminal("3\n"), /Automatic Junie CLI setup was unavailable/)
  assert.equal(readFileSync(projectConfig, "utf8"), projectContents)
  rmSync(junieConfig)
  assert.match(terminal("3\n", "", { JUNIE_HOME: dirname(dirname(projectConfig)) }), /Automatic Junie CLI setup was unavailable/)
  assert.equal(existsSync(junieConfig), false)
  assert.equal(readFileSync(projectConfig, "utf8"), projectContents)
  for (const settings of ['{"mcp-default-locations":false}', '{"mcp-locations":["../project/.junie/mcp"]}', '{invalid']) {
    writeFileSync(junieSettings, settings)
    const output = terminal("3\n")
    assert.match(output, /Automatic Junie CLI setup was unavailable/)
    assert.match(output, /mcp-locations or JUNIE_MCP_LOCATIONS/)
    assert.doesNotMatch(output, /Registered Epic with Junie CLI/)
    assert.equal(existsSync(junieConfig), false)
    assert.equal(readFileSync(junieSettings, "utf8"), settings)
    assert.equal(readFileSync(projectConfig, "utf8"), projectContents)
  }
  console.log("Passed POSIX terminal client menu, detection, manual fallback, skip, registration and no-clobber checks.")
}
// Windows file systems do not carry POSIX modes, so the mode checks run on POSIX hosts only.
const checksModes = process.platform !== "win32"
function privateToUser(...paths) {
  if (!checksModes) return
  for (const path of paths) assert.equal(statSync(path).mode & 0o077, 0, `${path} is open to other users`)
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
  // Start from a permissive umask so the private modes below come from the installer.
  if (checksModes) process.umask(0o022)
  run({ EPIC_DATABASE: posix(join(current, "epic.db")) }, /outside the epic-mcp installation directory/)
  run()
  assert.equal(readFileSync(join(current, "VERSION"), "utf8").trim(), state.version)
  assert(existsSync(database))
  privateToUser(base, current, dirname(database), database)
  if (checksModes) assert.equal(statSync(join(current, "Epic.Mcp.Host")).mode & 0o100, 0o100, "The host is not executable.")
  checkClientSetup()
  if (process.platform === "linux") checkClientMenu()
  const alternate = join(root, "alternate.db")
  writeText(alternate, "not a database\n")
  run({ EPIC_DATABASE: posix(alternate) }, /not a database/)
  writeText(join(current, "marker"), "previous\n")
  const previousHash = hash(database)
  state.version = "v0.0.2"
  const verify = ["--verify-attestation", "--client", "skip"]
  const verifyEnv = { FIXTURE_VERIFY_PROVENANCE: "1" }
  run({ ...verifyEnv, INVALID_TAG_COMMIT: "1" }, /did not return a valid Epic source commit/, verify)
  preserved(previousHash)
  run({ ...verifyEnv, FAIL_PROVENANCE: "1" }, /Build provenance verification failed/, verify)
  preserved(previousHash)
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
  // An installation made before the installer set a umask is open to other users. The update closes it.
  if (checksModes) {
    chmodSync(base, 0o755)
    chmodSync(database, 0o644)
  }
  assert.match(run(verifyEnv, undefined, verify), /Verified build provenance/)
  assert.equal(readFileSync(join(current, "VERSION"), "utf8").trim(), state.version)
  const updatedHash = hash(database)
  assert.match(run(verifyEnv, undefined, verify), /Already installed/)
  run({ ...verifyEnv, FAIL_PROVENANCE: "1" }, /Build provenance verification failed/, verify)
  assert.equal(hash(database), updatedHash)
  const backups = readdirSync(dirname(database)).filter(file => file.startsWith("epic.db.previous-"))
  assert.equal(backups.length, 1)
  assert.equal(hash(join(dirname(database), backups[0])), previousHash)
  privateToUser(base, current, database, join(dirname(database), backups[0]))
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
  console.log("Passed POSIX installer: release selection, setup, client registration output and config preservation, no-op, checksum, incomplete package, activation rollback, install lock, corrupt database, update and retained backup."
    + (checksModes ? " Installed files, the database and its backup are private to the user." : ""))
} finally {
  assert.equal(dirname(root), resolve(tmpdir()))
  assert.match(root.split(/[\\/]/).at(-1), /^epic-installer-/)
  rmSync(root, { recursive: true, force: true })
}
