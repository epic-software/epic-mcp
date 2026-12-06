import assert from "node:assert/strict"
import { readFileSync, readdirSync } from "node:fs"
import { test } from "node:test"
import { readEpicLaunch, readWorkspaceEntry, type EpicLaunch } from "../src/shell/launch.ts"
import type { WorkspaceEntry } from "@epic/web-ui/contracts"
import { callers, parsers, registries } from "./web-wire-parsers.ts"

const payloadRoot = new URL("../../../tests/Payloads/", import.meta.url)

function source(path: string) {
  return readFileSync(new URL("../src/" + path, import.meta.url), "utf8")
}

test("every frontend tool has a wire parser fixture", () => {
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
  selectionSource: launch => launch.selectionSource,
  catalogError: launch => launch.catalogError,
  workspaces: launch => launch.workspaces,
  reviewsAvailable: launch => launch.reviewsAvailable,
  canLinkWorkspaces: launch => launch.canLinkWorkspaces,
}

// A workspace as the shell keeps it: identity and repositories, which launch identities leave out.
function workspaceIdentity(value: unknown) {
  const { id, code, name, repositories } = value as Record<string, unknown>
  return { id, code, name, repositories }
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

function assertStandaloneWorkspaceLaunch(raw: Record<string, unknown>, name: string) {
  const launch = readEpicLaunch(raw)
  assert.ok(launch, name)
  assert.equal(launch.reviewsAvailable, raw.reviewsAvailable, name)
  assert.equal(launch.canLinkWorkspaces, raw.canLinkWorkspaces, name)
  assertShellReads(raw, readWorkspaceEntry(raw), entryReaders, name)
  for (const flag of ["reviewsAvailable", "canLinkWorkspaces"]) {
    assert.equal(readEpicLaunch({ ...raw, [flag]: undefined }), undefined, name + ": missing " + flag)
  }
}

test("launch fixtures keep every value the shell reads", async t => {
  const checks: Record<string, (raw: Record<string, unknown>, name: string) => void> = {
    epic_open: (raw, name) => {
      assert.equal(typeof raw.reviewsAvailable, "boolean", name)
      assert.equal(typeof raw.canLinkWorkspaces, "boolean", name)
      assertShellReads(raw, readEpicLaunch(raw), launchReaders, name)
    },
    workspace_open: assertStandaloneWorkspaceLaunch,
    create_workspace: assertStandaloneWorkspaceLaunch,
  }
  for (const [tool, check] of Object.entries(checks)) {
    const directory = new URL(`${tool}/`, payloadRoot)
    for (const example of readdirSync(directory).filter(name => name.endsWith(".json"))) {
      const name = `${tool}/${example}`
      await t.test(name, () => check(JSON.parse(readFileSync(new URL(example, directory), "utf8")), name))
    }
  }
})

test("launch parsing rejects unsupported view identifiers", () => {
  const entry = readEpicLaunch({ module: "reports", enabledModules: ["workspace", "reports"], reviewsAvailable: false, canLinkWorkspaces: false })
  assert.equal(entry, undefined)
})
