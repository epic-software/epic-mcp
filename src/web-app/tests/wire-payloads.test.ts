import assert from "node:assert/strict"
import { readFileSync, readdirSync } from "node:fs"
import { test } from "node:test"
import { designerParsers } from "../src/features/designer/designer-payloads.ts"
import { indexParsers } from "../src/features/index/index-payloads.ts"
import { readEpicLaunch, readWorkspaceEntry } from "../src/shell/launch.ts"

const payloadRoot = new URL("../../../tests/Payloads/", import.meta.url)
const parsers: Record<string, (value: unknown, path: string) => unknown> = {
  epic_open: readEpicLaunch,
  workspace_open: readWorkspaceEntry,
  index_catalog: indexParsers.catalog,
  designer_domain_list: designerParsers.designer_domain_list,
  designer_work_item_provider_list: designerParsers.designer_work_item_provider_list,
}

test("C# wire fixtures parse with the same frontend functions used by the app", () => {
  assert.deepEqual(readdirSync(payloadRoot).sort(), Object.keys(parsers).sort())
  for (const [tool, parse] of Object.entries(parsers)) {
    const directory = new URL(tool + "/", payloadRoot)
    const cases = readdirSync(directory).filter(name => name.endsWith(".json"))
    assert.ok(cases.length, tool)
    for (const example of cases) assert.notEqual(parse(JSON.parse(readFileSync(new URL(example, directory), "utf8")), ""), undefined, tool + "/" + example)
  }
  const denied = new URL("epic_open/workspace-refused.json", payloadRoot)
  const workspace = readEpicLaunch(JSON.parse(readFileSync(denied, "utf8")))
  assert.equal(workspace?.module, "index")
  assert.equal(workspace?.workspaces, undefined)
})

test("launch parsing keeps view identifiers for the feature registry to resolve", () => {
  const entry = readEpicLaunch({ module: "reports", enabledModules: ["workspace", "reports"] })
  assert.equal(entry?.module, "reports")
})
