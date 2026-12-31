import assert from "node:assert/strict"
import { createHash, generateKeyPairSync, sign } from "node:crypto"
import { execFileSync, spawnSync } from "node:child_process"
import { appendFileSync, chmodSync, cpSync, existsSync, mkdirSync, mkdtempSync, readFileSync, readdirSync, realpathSync, rmSync, statSync, symlinkSync, writeFileSync } from "node:fs"
import { tmpdir } from "node:os"
import { dirname, join, resolve } from "node:path"
import { DatabaseSync } from "node:sqlite"
import { verifyMcp } from "../dev/Test-EpicMcp.mjs"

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
  } else {
    const [, tag, asset] = url.match(/\/download\/([^/]+)\/([^/]+)$/)
    appendFileSync(join(process.env.EPIC_FIXTURE_ROOT, "requests"), asset + "\n")
    if (asset === state.missingAsset) {
      process.stdout.write("404")
      process.exit(22)
    }
    if (asset === "epic-release.json") {
      const manifest = JSON.stringify({ schema: state.manifestSchema ?? 1, version: state.manifestVersion ?? tag,
        commit: "a".repeat(40), assets: { "epic-linux-x64.tar.gz": state.manifestHash ?? state.hash, "epic-osx-arm64.tar.gz": state.manifestHash ?? state.hash } })
      writeText(output, manifest)
      const signature = sign("sha256", Buffer.from(manifest), state.signingKey)
      writeFileSync(join(process.env.EPIC_FIXTURE_ROOT, "signature"), state.truncateSignature ? signature.subarray(0, 100) : signature)
    } else if (asset === "epic-release.json.sig") {
      cpSync(join(process.env.EPIC_FIXTURE_ROOT, "signature"), output)
    } else if (asset.endsWith(".sha256")) {
      // The rollout installer still reads the checksums of immutable historical releases.
      writeFileSync(output, tag.startsWith("main-") ? state.hash : `${state.hash}  ${asset.slice(0, -".sha256".length)}\n`)
    } else cpSync(state.bundle, output)
  }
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
const generateKey = () => generateKeyPairSync("rsa", { modulusLength: 3072 })
const [oldKey, releaseKey, foreignKey] = [generateKey(), generateKey(), generateKey()]
const fixtureKey = key => key.privateKey.export({ type: "pkcs8", format: "pem" })
const state = { version: "v0.0.1", bundle, hash: "", signingKey: fixtureKey(releaseKey) }
const env = { ...process.env, EPIC_FIXTURE_ROOT: root, HOME: posix(root), ZDOTDIR: undefined, XDG_DATA_HOME: posix(localData), EPIC_DATABASE: posix(database),
  CODEX_HOME: posix(join(root, ".codex")), JUNIE_HOME: posix(join(root, ".junie")), CLAUDE_CONFIG_DIR: posix(root),
  OS_NAME: process.platform === "darwin" ? "Darwin" : "Linux", OS_ARCH: process.arch === "arm64" ? "arm64" : "x86_64" }
const sharedRuntime = existsSync(join(packageRoot, "ASP.NET-CORE-RUNTIME"))
const runtimeKey = process.platform === "darwin" ? "DOTNET_ROOT_ARM64" : "DOTNET_ROOT_X64"
const runtimeRoot = sharedRuntime && (env[runtimeKey] || env.DOTNET_ROOT)
const runtimeEnv = runtimeRoot ? { [runtimeKey]: runtimeRoot } : {}
const runtimeArgs = runtimeRoot ? ["--env", `${runtimeKey}=${runtimeRoot}`] : []
const rolloutInstaller = readFileSync(join(repository, "scripts/install.sh"), "utf8").replaceAll("\r", "")
const pins = [oldKey, releaseKey].map(key => key.publicKey.export({ type: "spki", format: "pem" })).join("")
const installer = rolloutInstaller.replace(/^manifest_policy=(rollout|required)$/m, "manifest_policy=required")
  .replace(/^(# BEGIN EPIC RELEASE KEYS\n)[\s\S]*?(^# END EPIC RELEASE KEYS$)/m, "$1" + pins + "$2")
const requests = join(root, "requests")

function run(extra = {}, expected, args = [], source = installer) {
  writeText(join(root, "state.json"), JSON.stringify(state))
  writeText(requests, "")
  const command = `
    ${process.env.EPIC_TEST_PYTHON ? `python3() { ${quote(posix(process.env.EPIC_TEST_PYTHON))} "$@"; }` : ""}
    curl() { ${quote(posix(process.execPath))} ${quote(posix(import.meta.filename))} --curl "$@"; }
    uname() { if [ "$1" = -s ]; then echo "\${OS_NAME:-Linux}"; else echo "\${OS_ARCH:-x86_64}"; fi; }
    codex() { echo 'Unexpected Codex invocation' >&2; exit 1; }
    claude() { echo 'Unexpected Claude Code invocation' >&2; exit 1; }
    junie() { echo 'Unexpected Junie invocation' >&2; exit 1; }
    ${extra.MISSING_OPENSSL ? "PATH=/nonexistent; tar() { return 90; }; python3() { return 90; }" : ""}
    mv() { if [ "\${FAIL_ACTIVATION:-0}" = 1 ] && [ "\${1##*/}" = contents ]; then echo 'Injected activation failure' >&2; return 1; fi; command mv "$@"; }
    ${source}
  `
  const result = spawnSync(shell, ["-s", "--", ...args], { input: command, cwd: root, env: { ...env, ...extra }, encoding: "utf8", timeout: 120_000, windowsHide: true })
  const output = result.stdout + result.stderr
  if (expected) {
    assert.notEqual(result.status, 0, output)
    assert.match(output, expected)
  } else assert.equal(result.status, 0, output)
  return output
}

async function checkClientSetup() {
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
  function printedArguments(client, output) {
    const command = output.split(/\r?\n/).find(line => line.startsWith(`${client} mcp add`))
    assert(command, output)
    const registration = spawnSync(shell, ["-c", `${client}() { printf '%s\\n' "$@"; }\n${command}`], { cwd: root, env, encoding: "utf8" })
    assert.equal(registration.status, 0, registration.stderr)
    return registration.stdout.trimEnd().split(/\r?\n/)
  }
  const codex = run()
  const args = ["--env", `EPIC_DATABASE=${posix(database)}`, "--env", `MCP_MODULES=${modules}`, ...runtimeArgs, "--", host]
  assert.deepEqual(printedArguments("codex", codex), ["mcp", "add", "epic", ...args])
  assert.equal(run({}, undefined, ["--client", "codex"]), codex)
  run({}, /--client needs codex, claude, junie, or skip/, ["--client", "unknown"])
  run({}, /--client needs codex, claude, junie, or skip/, ["--client"])
  assert.match(run({}, undefined, ["--client", "skip"]), /Client setup skipped/)

  const claude = run({}, undefined, ["--client", "claude"])
  assert.match(claude, /Already installed/)
  assert.doesNotMatch(claude, /Register with Codex/)
  assert.equal(run({}, undefined, ["--client", "claude"]), claude)
  assert.deepEqual(printedArguments("claude", claude), ["mcp", "add", "--scope", "user", "--transport", "stdio", "epic", ...args])

  const junie = run({}, undefined, ["--client", "junie"])
  assert.match(junie, /Already installed/)
  assert.doesNotMatch(junie, /Register with Codex/)
  assert.equal(run({}, undefined, ["--client", "junie"]), junie)
  const json = junie.slice(junie.indexOf("{"), junie.lastIndexOf("}") + 1)
  assert.deepEqual(JSON.parse(json), { mcpServers: { epic: { command: host, args: [], env: { EPIC_DATABASE: posix(database), MCP_MODULES: modules, ...runtimeEnv } } } })

  if (process.platform === "linux" && sharedRuntime) {
    const dotnet = execFileSync(shell, ["-c", "command -v dotnet"], { encoding: "utf8" }).trim()
    const runtimeRoot = join(root, "client's $runtime")
    symlinkSync(dirname(realpathSync(dotnet)), runtimeRoot, "dir")
    const output = run({ DOTNET_ROOT: runtimeRoot, DOTNET_ROOT_X64: "" }, undefined, ["--client", "junie"])
    const server = JSON.parse(output.slice(output.indexOf("{"), output.lastIndexOf("}") + 1)).mcpServers.epic
    assert.equal(server.env.DOTNET_ROOT_X64, runtimeRoot)
    const command = join(base, "bin", "epic")
    assert(readFileSync(command, "utf8").includes("export DOTNET_ROOT_X64=" + quote(runtimeRoot)))
    await verifyMcp(server)
  }
  for (const [config, contents] of configs) assert.equal(readFileSync(config, "utf8"), contents)
}

function checkClientMenu() {
  const bin = join(root, "bin")
  mkdirSync(bin)
  const installerPath = join(root, "install.sh")
  const mockCurl = `curl() { ${quote(process.execPath)} ${quote(import.meta.filename)} --curl "$@"; }\n`
  writeFileSync(installerPath, mockCurl + installer)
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

  function terminal(input, args = "", extra = {}, timeout = options.timeout) {
    const command = `/bin/sh ${quote(installerPath)} --version ${state.version} ${args}`
    const result = spawnSync("script", ["-qec", command, "/dev/null"], { ...options, input, timeout, env: { ...menuEnv, ...extra } })
    assert.equal(result.status, 0, result.error?.message ?? (result.stdout + result.stderr))
    return result.stdout.replaceAll("\r", "")
  }

  const menu = terminal("9\n4,1\n12\n\n")
  assert.match(menu, /1\) Codex \(CLI detected/)
  assert.match(menu, /2\) Claude Code \(CLI detected/)
  assert.match(menu, /3\) JetBrains Junie \(CLI unavailable/)
  assert.equal((menu.match(/Enter 1, 2, or 3 separated by commas/g) ?? []).length, 3)
  assert.match(menu, /Client setup skipped/)
  assert.match(terminal("3\n"), /Manual standalone IDE setup/)
  assert.doesNotMatch(terminal("1\n", "", { CI: "true" }), /Choose Epic MCP clients/)
  assert.match(terminal("1\n", "--client skip"), /Client setup skipped/)
  assert.match(terminal("1\n", "--client claude"), /^claude mcp add /m)
  const piped = spawnSync(shell, ["-s", "--", "--version", state.version], { ...options, input: installer })
  assert.equal(piped.status, 0, piped.error?.message ?? piped.stderr)
  assert.match(piped.stdout, /^codex mcp add /m)
  assert.doesNotMatch(piped.stdout, /Choose Epic MCP clients/)
  assert.equal(existsSync(codexArgs), false)
  assert.equal(existsSync(claudeArgs), false)

  assert.match(terminal("1\n", "", { EPIC_GET_FAIL: "1" }), /^codex mcp add /m)
  assert.equal(existsSync(codexArgs), false)
  const multiple = terminal("2, 1,1,3\n")
  assert.match(multiple, /Manual standalone IDE setup/)
  assert.doesNotMatch(multiple, /already has an epic entry|already exists in user config/)
  const host = join(current, "Epic.Mcp.Host")
  const epicArgs = ["--env", `EPIC_DATABASE=${database}`, "--env", "MCP_MODULES=reviews,index,workspace-catalog", ...runtimeArgs, "--", host].join("\n") + "\n"
  assert.equal(readFileSync(codexArgs, "utf8"), `mcp\nadd\nepic\n${epicArgs}`)
  writeFileSync(codexArgs, "existing Codex registration")
  assert.match(terminal("1\n"), /Codex already has an epic entry/)
  assert.equal(readFileSync(codexArgs, "utf8"), "existing Codex registration")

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
    epic: { command: host, args: [], env: { EPIC_DATABASE: database, MCP_MODULES: "reviews,index,workspace-catalog", ...runtimeEnv } } } })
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
  // A fresh install also extracts the package and prepares a new database.
  const progress = terminal("4\n", "", {
    XDG_DATA_HOME: join(root, "interactive data"), EPIC_DATABASE: join(root, "interactive database", "epic.db"),
  }, 120_000)
  assert.match(progress, /[|/-] Preparing your database[.]{3}/)
  assert.match(progress, /Installed/)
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
function manifestRefusal(expected, previousHash, tag, assetRequests, extra = {}) {
  run(extra, expected, ["--version", tag])
  preserved(previousHash)
  assert.deepEqual(readFileSync(requests, "utf8").split("\n").filter(Boolean), assetRequests)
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
  run({ OS_NAME: "Darwin", OS_ARCH: "x86_64" }, /Supported release platforms/)
  state.manifestVersion = "v0.0.1-beta.3"
  assert.match(run(), /Verified release manifest: v0\.0\.1/)
  delete state.manifestVersion
  assert.equal(readFileSync(join(current, "VERSION"), "utf8").trim(), state.version)
  assert(existsSync(database))
  privateToUser(base, current, dirname(database), database)
  if (checksModes) assert.equal(statSync(join(current, "Epic.Mcp.Host")).mode & 0o100, 0o100, "The host is not executable.")
  if (process.platform === "linux") {
    const binCommand = join(base, "bin", "epic")
    const profile = join(root, ".profile")
    const original = readFileSync(profile, "utf8")
    const login = spawnSync(shell, ["-c", '. "$HOME/.profile"; command -v epic; epic'], { cwd: root, env, encoding: "utf8" })
    assert.equal(login.status, 0, login.stderr)
    assert.deepEqual(login.stdout.trim().split("\n"), [binCommand, "Usage: epic dashboard"])
    run({}, undefined, ["--client", "skip"])
    assert.equal(readFileSync(profile, "utf8"), original)

    const collision = join(root, "epic")
    writeFileSync(collision, "#!/bin/sh\nexit 1\n", { mode: 0o700 })
    const message = run({ PATH: root + ":" + env.PATH }, undefined, ["--client", "skip"])
    assert(message.includes(`Use ${quote(binCommand)} dashboard.`))

    const launcher = readFileSync(binCommand)
    writeFileSync(binCommand, "#!/bin/sh\n# Epic MCP managed launcher\nexit 1\n")
    run({}, undefined, ["--client", "skip"])
    assert.deepEqual(readFileSync(binCommand), launcher)
    const previous = launcher.toString().replace(/^export DOTNET_ROOT_X64=.*\n/m, "")
    writeFileSync(binCommand, previous.replace("# Epic MCP managed launcher\n", "").replace(" --epic-cli", ""))
    run({}, undefined, ["--client", "skip"])
    assert.deepEqual(readFileSync(binCommand), launcher)
    writeFileSync(binCommand, "# unrelated command\n")
    const fallback = run({}, undefined, ["--client", "skip"])
    assert.match(fallback, /An existing command is already at/)
    assert(fallback.includes(`run ${quote(join(current, "Epic.Mcp.Host"))} dashboard.`))
    assert.equal(readFileSync(binCommand, "utf8"), "# unrelated command\n")
    writeFileSync(binCommand, launcher)
  }
  await checkClientSetup()
  if (process.platform === "linux") checkClientMenu()
  const alternate = join(root, "alternate.db")
  writeText(alternate, "not a database\n")
  run({ EPIC_DATABASE: posix(alternate) }, /not a database/)
  writeText(join(current, "marker"), "previous\n")
  const dashboard = join(import.meta.dirname, "installed-dashboard.mjs")
  execFileSync(process.execPath, [dashboard, "seed", database])
  const previousHash = hash(database)
  state.version = "v0.0.2"
  if (checksModes && existsSync(join(fixture, "ASP.NET-CORE-RUNTIME"))) {
    const unavailableRuntime = join(root, "unavailable-runtime")
    mkdirSync(unavailableRuntime)
    const output = run({ CI: "1", DOTNET_ROOT: unavailableRuntime, DOTNET_ROOT_X64: unavailableRuntime,
      DOTNET_ROOT_ARM64: unavailableRuntime }, new RegExp(`Install the ${process.arch} ASP.NET Core Runtime 11`))
    assert(output.includes(`Update or clear ${runtimeKey}=${unavailableRuntime}`), output)
    assert.doesNotMatch(output, /Preparing a database copy/)
    preserved(previousHash)
  }
  if (/^manifest_policy=rollout$/m.test(rolloutInstaller)) {
    const validHash = state.hash
    state.hash = "0".repeat(64)
    run({}, /Checksum verification failed/, [], rolloutInstaller)
    preserved(previousHash)
    state.hash = validHash
  }
  const pair = ["epic-release.json", "epic-release.json.sig"]
  state.signingKey = fixtureKey(foreignKey)
  manifestRefusal(/not signed by the Epic release key/, previousHash, state.version, pair)
  state.signingKey = fixtureKey(releaseKey)
  state.truncateSignature = true
  manifestRefusal(/not signed by the Epic release key/, previousHash, state.version, pair)
  delete state.truncateSignature
  state.manifestVersion = "v1.0.0-beta.3"
  manifestRefusal(/belongs to v1\.0\.0-beta\.3, not v9\.0\.0-beta\.1/, previousHash, "v9.0.0-beta.1", pair)
  manifestRefusal(/belongs to v1\.0\.0-beta\.3, not v0\.0\.2/, previousHash, state.version, pair)
  delete state.manifestVersion
  state.manifestSchema = 2
  manifestRefusal(/Unsupported signed release manifest schema/, previousHash, state.version, pair)
  delete state.manifestSchema
  state.manifestHash = "incorrect"
  manifestRefusal(/no valid SHA-256/, previousHash, state.version, pair)
  state.missingAsset = "epic-release.json"
  manifestRefusal(/carries no signed manifest/, previousHash, "main-45-1", [state.missingAsset])
  state.missingAsset = "epic-release.json.sig"
  manifestRefusal(/carries no signed manifest/, previousHash, state.version, pair)
  delete state.missingAsset
  state.manifestHash = state.hash
  state.bundle = join(root, "modified.tar.gz")
  cpSync(bundle, state.bundle)
  appendFileSync(state.bundle, Buffer.from([0]))
  state.hash = hash(state.bundle)
  manifestRefusal(/differs from the signed manifest/, previousHash, state.version, [...pair, `epic-${process.platform === "darwin" ? "osx-arm64" : "linux-x64"}.tar.gz`])
  delete state.manifestHash
  state.bundle = bundle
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
  const record = join(current, "DATABASE")
  const defaultDatabase = join(localData, "Epic", "epic.db")
  const noOverride = { EPIC_DATABASE: undefined }
  const originalRecord = readFileSync(record)
  rmSync(record)
  run(noOverride, /--database/)
  for (const invalid of ["", "relative.db", posix(database) + "\nextra", posix(join(root, "missing.db"))]) {
    writeText(record, invalid)
    run(noOverride, /--database/)
    preserved(previousHash)
  }
  assert(!existsSync(join(root, "missing.db")))
  writeFileSync(record, originalRecord)

  // An installation made before the installer set a umask is open to other users. The update closes it.
  if (checksModes) {
    chmodSync(base, 0o755)
    chmodSync(database, 0o644)
  }
  const updated = run(noOverride)
  assert(updated.includes(quote(`EPIC_DATABASE=${posix(database)}`)))
  assert.equal(readFileSync(record, "utf8").trim(), posix(database))
  assert(!existsSync(defaultDatabase))
  if (process.platform === "linux") {
    const registration = readFileSync(join(root, "claude-args"), "utf8").split("\n")
    assert(registration.includes(`EPIC_DATABASE=${database}`))
  }
  const reopened = new DatabaseSync(database, { readOnly: true })
  assert.equal(reopened.prepare("SELECT Name FROM Workspaces WHERE Code = 'SECOND'").get().Name, "Second")
  reopened.close()
  assert.equal(readFileSync(join(current, "VERSION"), "utf8").trim(), state.version)
  const backups = readdirSync(dirname(database)).filter(file => file.startsWith("epic.db.previous-"))
  assert.equal(backups.length, 1)
  assert.equal(hash(join(dirname(database), backups[0])), previousHash)
  privateToUser(base, current, database, join(dirname(database), backups[0]))
  if (process.platform !== "win32") {
    execFileSync(process.execPath, [dashboard, "launch", database, join(base, "bin")], { env, stdio: "inherit" })
  }

  const fresh = join(root, "fresh")
  run({ ...noOverride, XDG_DATA_HOME: posix(fresh) })
  assert(existsSync(join(fresh, "Epic", "epic.db")))
  const override = join(root, "override.db")
  writeText(record, "")
  run({}, undefined, ["--database", posix(override)])
  assert.equal(readFileSync(record, "utf8").trim(), posix(override))
  assert(existsSync(override))
  run({}, undefined, ["--beta"])
  assert.equal(readFileSync(record, "utf8").trim(), posix(database))
  assert.equal(readFileSync(join(current, "VERSION"), "utf8").trim(), "v0.0.3-beta.101")
  let finalVersion = "v0.0.3-beta.101"
  if (/^manifest_policy=rollout$/m.test(rolloutInstaller)) {
    finalVersion = "main-45-1"
    run({}, undefined, ["--version", finalVersion], rolloutInstaller)
  }
  run({}, /mutually exclusive/, ["--beta", "--version", "v0.0.1"])
  state.stableStatus = 404
  run({}, /No stable release is available/)
  state.stableStatus = 503
  assert.doesNotMatch(run({}, /GitHub HTTP 503/), /opt in/)
  state.stableTransportError = true
  assert.doesNotMatch(run({}, /Could not reach GitHub/), /opt in/)
  assert.equal(readFileSync(join(current, "VERSION"), "utf8").trim(), finalVersion)
  console.log("Passed POSIX installer: signed manifests, release selection, client setup, bundle and database validation, rollback, update and retained backup."
    + (checksModes ? " Installed files, the database and its backup are private to the user." : ""))
} finally {
  assert.equal(dirname(root), resolve(tmpdir()))
  assert.match(root.split(/[\\/]/).at(-1), /^epic-installer-/)
  rmSync(root, { recursive: true, force: true })
}
