import assert from "node:assert/strict"
import { test } from "node:test"

import { changedFileId, changedFileTree, changedFileType } from "../src/features/workspace/changed-file-tree.ts"
import type { ChangedFile } from "../src/features/workspace/workspace-contracts.ts"

test("changed paths share folders, sort folders before files and retain the patch target", () => {
  const files: ChangedFile[] = [
    { path: "README.md", layer: "unstaged", status: "M" },
    { path: "src/z.ts", layer: "unstaged", status: "A" },
    { path: "src/api/handler.ts", layer: "unstaged", status: "M" },
    { path: "src/a.ts", layer: "unstaged", status: "D" },
  ]
  const { nodes, rootId, expandedItems } = changedFileTree(files)
  const root = nodes.get(rootId)!
  assert.deepEqual(root.children.map(id => nodes.get(id)!.name), ["src", "README.md"])
  const source = nodes.get(root.children[0])!
  assert.deepEqual(source.children.map(id => nodes.get(id)!.name), ["api", "a.ts", "z.ts"])
  assert.equal(nodes.get(changedFileId(files[2]))!.file, files[2])
  assert.equal(nodes.get(changedFileId(files[2]))!.path, "src/api/handler.ts")
  assert.equal(expandedItems.length, 3)
  assert(expandedItems.every(id => !nodes.get(id)!.file))
  assert.deepEqual(files.map(file => file.path), ["README.md", "src/z.ts", "src/api/handler.ts", "src/a.ts"])
})

test("identical paths in separate change layers keep distinct file and folder identities", () => {
  const staged: ChangedFile = { path: "src/shared.ts", layer: "staged", status: "M" }
  const unstaged: ChangedFile = { ...staged, layer: "unstaged" }
  const { nodes, rootId } = changedFileTree([staged, unstaged])
  assert.notEqual(changedFileId(staged), changedFileId(unstaged))
  assert.equal(nodes.get(rootId)!.children.length, 2)
  assert.equal(nodes.get(changedFileId(staged))!.file, staged)
  assert.equal(nodes.get(changedFileId(unstaged))!.file, unstaged)
})

test("renames use their new hierarchy and preserve the old path as patch evidence", () => {
  const file: ChangedFile = { path: "new/name.ts", oldPath: "old/name.ts", layer: "committed", status: "R" }
  const { nodes, rootId } = changedFileTree([file])
  assert.deepEqual(nodes.get(rootId)!.children.map(id => nodes.get(id)!.path), ["new"])
  assert.equal(nodes.get(changedFileId(file))!.name, "name.ts")
  assert.equal(nodes.get(changedFileId(file))!.file?.oldPath, "old/name.ts")
})

test("untracked directory entries remain selectable patch targets without invented children", () => {
  const directory: ChangedFile = { path: "src/generated/", layer: "unstaged", status: "?" }
  const { nodes, rootId } = changedFileTree([directory])
  const source = nodes.get(nodes.get(rootId)!.children[0])!
  assert.equal(source.name, "src")
  const entry = nodes.get(source.children[0])!
  assert.equal(entry.name, "generated")
  assert.equal(entry.path, "src/generated/")
  assert.equal(entry.file, directory)
  assert.deepEqual(entry.children, [])
})

test("case-sensitive and special Git paths retain separate identities without object-key collisions", () => {
  const files: ChangedFile[] = ["Src/a.ts", "src/a.ts", "__proto__/constructor", "a:b/name [1].ts", "file\\name.ts"]
    .map(path => ({ path, layer: "conflict", status: "U" }))
  const { nodes } = changedFileTree(files)
  assert.equal(new Set(files.map(changedFileId)).size, files.length)
  for (const file of files) assert.equal(nodes.get(changedFileId(file))!.file, file)
  assert.equal(nodes.get(changedFileId(files[4]))!.name, "file\\name.ts")
  const empty = changedFileTree([])
  assert.deepEqual(empty.nodes.get(empty.rootId)!.children, [])
})

test("file icons recognize C#, PowerShell, JavaScript and Markdown extensions without changing Git paths", () => {
  for (const [type, paths] of [
    ["csharp", ["src/Aggregate.cs", "scripts/probe.CSX"]],
    ["powershell", ["scripts/build.ps1", "tools/Module.psm1", "tools/Module.PSD1"]],
    ["javascript", ["src/app.js", "src/view.jsx", "scripts/start.mjs", "scripts/test.CJS"]],
    ["markdown", ["docs/README.md", "docs/design.MARKDOWN"]],
  ] as const) for (const path of paths) assert.equal(changedFileType(path), type, path)
  for (const path of ["README", "cs", "config.json", "docs.md/README", "scripts.ps1/", "src/file.ts"]) {
    assert.equal(changedFileType(path), undefined, path)
  }
})
