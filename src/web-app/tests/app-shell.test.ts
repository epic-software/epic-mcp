import assert from "node:assert/strict"
import { test } from "node:test"
import { workspaceShell, type ShellViewModel } from "../src/viewmodels/app-shell.ts"

const shell: ShellViewModel = {
  brand: { name: "Workspace", description: "Build your app", home: "changes" },
  primaryNavigation: [{ id: "changes", title: "CHANGES" }],
  groups: [{ title: "Workspace", items: [{ id: "integrations", title: "Integrations" }] }],
  footer: { title: "Support", items: [] },
}

test("navigation uses the persisted workspace key and display name without changing its destinations", () => {
  const navigation = workspaceShell(shell, { id: "workspace", code: "eneco-pricing", name: "Eneco GES" })
  assert.deepEqual(navigation.brand, { name: "eneco-pricing", description: "Eneco GES", home: "changes" })
  assert.equal(navigation.groups[0].title, "eneco-pricing")
  assert.deepEqual(navigation.groups[0].items, shell.groups[0].items)
  assert.deepEqual(navigation.primaryNavigation, shell.primaryNavigation)
  assert.equal(shell.brand.name, "Workspace")
  assert.equal(shell.groups[0].title, "Workspace")
})

test("empty or unselected workspaces keep the generic navigation label", () => {
  assert.deepEqual(workspaceShell(shell, undefined), shell)
})
