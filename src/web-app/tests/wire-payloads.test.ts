import assert from "node:assert/strict"
import { readFileSync, readdirSync } from "node:fs"
import { test } from "node:test"
import { designerParsers } from "../src/features/designer/designer-payloads.ts"
import { indexParsers } from "../src/features/index/index-payloads.ts"
import { readEpicLaunch, readWorkspaceEntry, type EpicLaunch } from "../src/shell/launch.ts"
import type { WorkspaceEntry } from "@epic/web-ui/contracts"

import * as workspace from "../src/lib/workspace-payloads.ts"
import * as review from "../src/features/reviews/review-payloads.ts"
import * as pullRequest from "../src/features/reviews/pull-request-payloads.ts"

const payloadRoot = new URL("../../../tests/Payloads/", import.meta.url)
const parsers: Record<string, (value: unknown, path: string) => unknown> = {
  ...designerParsers,
  epic_open: readEpicLaunch,
  workspace_open: readWorkspaceEntry,
  create_workspace: readWorkspaceEntry,
  workspace_context_link: workspace.workspaceContextSelection,
  workspace_context_unlink: workspace.workspaceContextSelection,
  workspace_context_resolve: workspace.workspaceContextSelection,
  workspace_browse_folders: workspace.repositoryFolderListing,
  workspace_launch: workspace.workspaceIdentity,
  repository_changes_list: workspace.repositoryChangeList,
  repository_commits_list: workspace.repositoryCommits,
  repository_changes_patch: workspace.repositoryPatch,
  settings_pages_list: workspace.settingsPages,
  settings_page_get: workspace.settingsValues,
  settings_page_save: workspace.settingsValues,
  workspace_flag_decide: review.flagDecisionReceipt,
  reviews_finding_comment_post: review.findingCommentReceipt,
  reviews_finding_issue_target: review.findingIssueTarget,
  reviews_finding_issue_open: review.findingIssueReceipt,
  workspace_findings_list: review.reviewSnapshot,
  reviews_finding_detail: review.findingDetail,
  reviews_flag_detail: review.flagDetail,
  reviews_catalog: pullRequest.reviewCatalog,
  reviews_list: pullRequest.reviewMembership,
  reviews_pull_request_review: pullRequest.pullRequestSummary,
  reviews_pull_request_detail: pullRequest.pullRequestDetail,
}

function source(path: string) {
  return readFileSync(new URL("../src/" + path, import.meta.url), "utf8")
}

const indexTools = [...source("features/index/gateway.ts").matchAll(/^  (\w+): "(index_\w+)",$/gm)]
for (const [, operation, name] of indexTools) {
  assert.ok(Object.hasOwn(indexParsers, operation), operation)
  parsers[name] = indexParsers[operation as keyof typeof indexParsers]
}

test("every frontend tool has a wire parser fixture", () => {
  assert.equal(indexTools.length, Object.keys(indexParsers).length)
  const gateways = [
    "features/workspace/workspace-tools.ts",
    "features/workspace/settings-tools.ts",
    "features/reviews/review-tools.ts",
    "shell/workspace-links.ts",
  ]
  const calledTools = gateways.flatMap(path =>
    [...source(path).matchAll(/\b(?:call|scoped)\("([a-z0-9_]+)"/g)].map(([, tool]) => tool))
  const launchTools = ["epic_open", "workspace_open", "create_workspace"]
  const expected = new Set([...calledTools, ...launchTools, ...Object.keys(designerParsers), ...indexTools.map(([, , name]) => name)])
  assert.deepEqual(Object.keys(parsers).sort(), [...expected].sort())
  assert.deepEqual(readdirSync(payloadRoot).sort(), [...expected].sort())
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
