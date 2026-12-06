import assert from "node:assert/strict"
import { readFileSync, readdirSync } from "node:fs"
import { test } from "node:test"
import { designerParsers } from "../src/features/designer/designer-payloads.ts"
import { indexParsers } from "../src/features/index/index-payloads.ts"
import { reviewParsers } from "../src/features/reviews/review-tools.ts"
import { settingsParsers } from "../src/features/workspace/settings-tools.ts"
import { workspaceParsers } from "../src/features/workspace/workspace-tools.ts"
import { launchParsers, readEpicLaunch, readWorkspaceEntry, type EpicLaunch } from "../src/shell/launch.ts"
import { workspaceLinkParsers } from "../src/shell/workspace-links.ts"
import type { WorkspaceEntry } from "@epic/web-ui/contracts"

type Registry = Record<string, (value: unknown, path: string) => unknown>

const payloadRoot = new URL("../../../tests/Payloads/", import.meta.url)

function source(path: string) {
  return readFileSync(new URL("../src/" + path, import.meta.url), "utf8")
}

// Index calls a tool per operation, and its gateway names the tool of each operation.
const indexTools = [...source("features/index/gateway.ts").matchAll(/^  (\w+): "(index_\w+)",$/gm)]
const indexToolParsers: Registry = {}
for (const [, operation, name] of indexTools) {
  assert.ok(Object.hasOwn(indexParsers, operation), operation)
  indexToolParsers[name] = indexParsers[operation as keyof typeof indexParsers]
}

// Each module that calls tools, with the registry its calls take their parsers from. The tool clients bind every
// call to that registry, so a call cannot pass another parser and a tool the registry leaves out does not compile.
const callers: Record<string, Registry> = {
  "features/designer/designer-gateway.ts": designerParsers,
  "features/index/gateway.ts": indexToolParsers,
  "features/workspace/workspace-tools.ts": workspaceParsers,
  "features/workspace/settings-tools.ts": settingsParsers,
  "features/reviews/review-tools.ts": reviewParsers,
  "shell/workspace-links.ts": workspaceLinkParsers,
  "shell/epic-shell.tsx": launchParsers,
}
// The host shows the app these results, and the app reads each one as a launch (shell/connect.tsx).
const hostResults: Registry = { epic_open: readEpicLaunch, create_workspace: readEpicLaunch }
const registries = [...Object.values(callers), hostResults]
const parsers: Registry = Object.assign({}, ...registries)

test("every frontend tool has a wire parser fixture", () => {
  assert.equal(indexTools.length, Object.keys(indexParsers).length)
  const tools = registries.flatMap(registry => Object.keys(registry))
  assert.deepEqual(tools.filter((tool, index) => tools.indexOf(tool) !== index), [], "a tool is in two registries")
  assert.deepEqual(readdirSync(payloadRoot).sort(), tools.sort())
})

// A tool client anywhere else could call a tool, or parse its result, outside every registry above.
test("the app calls tools only from the modules with a parser registry", () => {
  const clients = readdirSync(new URL("../src/", import.meta.url), { recursive: true, encoding: "utf8" })
    .map(path => path.replaceAll("\\", "/"))
    .filter(path => /\.[cm]?tsx?$/.test(path) && path !== "lib/workspace-tool-client.ts")
    .filter(path => /\b(?:createToolClient|workspaceToolClient|callServerTool)\b/.test(source(path)))
  assert.deepEqual(clients.sort(), Object.keys(callers).sort())
})

test("C# wire fixtures parse with the same frontend functions used by the app", async t => {
  for (const [tool, parse] of Object.entries(parsers)) {
    const directory = new URL(tool + "/", payloadRoot)
    const cases = readdirSync(directory).filter(name => name.endsWith(".json"))
    assert.ok(cases.length, tool)
    for (const example of cases) {
      await t.test(tool + "/" + example, () => {
        const value = JSON.parse(readFileSync(new URL(example, directory), "utf8"))
        assert.notEqual(parse(value, ""), undefined)
      })
    }
  }
})

type Readers<T> = Record<string, (value: T) => unknown>

// How the shell reads each member of a launch result. A host member without a reader fails, and so does a reader
// that loses the host's value, so a renamed or retyped launch field cannot pass as an empty selection.
const entryReaders: Readers<WorkspaceEntry> = {
  mode: entry => entry.mode,
  firstWorkspace: entry => entry.mode === "setup" ? entry.firstWorkspace : false,
  draftId: entry => entry.mode === "setup" ? entry.draftId : null,
  workspace: entry => entry.workspace,
  workspaces: entry => entry.workspaces,
  reviewsAvailable: entry => entry.reviewsAvailable,
  canLinkWorkspaces: entry => entry.canLinkWorkspaces,
  context: entry => entry.context,
  selectionSource: entry => entry.selectionSource,
}
const launchReaders: Readers<EpicLaunch> = {
  enabledModules: launch => launch.enabledModules,
  module: launch => launch.module,
  workspaceEntry: launch => launch.workspaceEntry,
  workspaceError: launch => launch.workspaceError,
  workspaceContext: launch => launch.workspaceContext,
  workspaceId: launch => launch.workspaceId,
  linkedWorkspaceId: launch => launch.linkedWorkspaceId,
  selectionSource: launch => launch.linkedSource,
  workspaces: launch => launch.workspaces,
  reviewsAvailable: launch => launch.reviewsAvailable,
  canLinkWorkspaces: launch => launch.canLinkWorkspaces,
}

// A workspace as the shell keeps it: identity and repositories, which launch identities leave out.
function workspaceIdentity(value: unknown) {
  const { id, code, name, repositories } = value as Record<string, unknown>
  return { id, code, name, repositories: repositories ?? [] }
}

function wireValue(key: string, value: unknown): unknown {
  if (key === "workspace") return value === null ? null : workspaceIdentity(value)
  if (key === "workspaces") return Array.isArray(value) ? value.map(workspaceIdentity) : null
  return value
}

function assertShellReads<T>(raw: Record<string, unknown>, parsed: T | undefined, readers: Readers<T>, name: string) {
  assert.ok(parsed, name)
  for (const [key, value] of Object.entries(raw)) {
    assert.ok(Object.hasOwn(readers, key), `${name}: the shell reads no ${key}`)
    const actual: unknown = readers[key](parsed) ?? null
    if (key === "workspaceEntry" && value !== null) {
      assertShellReads(value as Record<string, unknown>, actual as WorkspaceEntry, entryReaders, `${name}.workspaceEntry`)
    } else {
      assert.deepEqual(actual, wireValue(key, value), `${name}: ${key}`)
    }
  }
}

test("launch fixtures keep every value the shell reads", async t => {
  const checks: Record<string, (raw: Record<string, unknown>, name: string) => void> = {
    epic_open: (raw, name) => assertShellReads(raw, readEpicLaunch(raw), launchReaders, name),
    workspace_open: (raw, name) => assertShellReads(raw, readWorkspaceEntry(raw), entryReaders, name),
    create_workspace: (raw, name) => assertShellReads(raw, readWorkspaceEntry(raw), entryReaders, name),
  }
  for (const [tool, check] of Object.entries(checks)) {
    const directory = new URL(`${tool}/`, payloadRoot)
    for (const example of readdirSync(directory).filter(name => name.endsWith(".json"))) {
      const name = `${tool}/${example}`
      await t.test(name, () => check(JSON.parse(readFileSync(new URL(example, directory), "utf8")), name))
    }
  }
})

test("launch parsing keeps view identifiers for the feature registry to resolve", () => {
  const entry = readEpicLaunch({ module: "reports", enabledModules: ["workspace", "reports"] })
  assert.equal(entry?.module, "reports")
})
