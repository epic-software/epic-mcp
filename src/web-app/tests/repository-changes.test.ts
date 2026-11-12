import assert from "node:assert/strict"
import { test } from "node:test"
import { changesPage, nextCommitIndex, patchRows } from "../src/lib/repository-changes.ts"

test("Changes uses the shared breadcrumb with repository name and current HEAD only", () => {
  const onSelect = () => {}
  const page = changesPage({ repositoryId: "repo", repositoryName: "Billing", headCommit: "abcdef0123456789", onSelect })
  assert.equal(page.id, "changes")
  assert.deepEqual(page.breadcrumbs.map(crumb => crumb.title), ["Changes", "Billing", "abcdef01"])
  assert.equal(page.breadcrumbs[0].onSelect, onSelect)
  assert.equal(page.breadcrumbs[1].onSelect, onSelect)
  assert(page.breadcrumbs[0].showOnMobile)
  assert.equal(changesPage({ repositoryId: "repo", repositoryName: "Billing", headCommit: null, onSelect }).breadcrumbs[2].title, "No commits yet")
  assert.equal(changesPage({ repositoryId: "repo", repositoryName: "Billing", headCommit: undefined, onSelect }).breadcrumbs[2].title, "Reading commit...")
})

test("diff presentation hides Git metadata and preserves line numbers and authored whitespace", () => {
  const rows = patchRows([
    "diff --git a/file.cs b/file.cs", "index 123..456 100644", "--- a/file.cs", "+++ b/file.cs",
    "@@ -4,2 +4,3 @@", " unchanged", "-  old", "+  new", "+extra", "",
  ].join("\r\n"))
  assert.deepEqual(rows, [
    { kind: "hunk", text: "Lines 4 to 6" },
    { kind: "context", text: "unchanged", oldLine: 4, newLine: 4 },
    { kind: "deletion", text: "  old", oldLine: 5 },
    { kind: "addition", text: "  new", newLine: 5 },
    { kind: "addition", text: "extra", newLine: 6 },
  ])
})

test("source lines resembling Git headers survive and later hunks reset both line counters", () => {
  const rows = patchRows(["diff --git a/f b/f", "@@ -1 +1 @@", "--- source", "+++ source", "@@ -10,0 +11 @@", "+added", "\\ No newline at end of file"].join("\n"))
  assert.deepEqual(rows, [
    { kind: "hunk", text: "Line 1" },
    { kind: "deletion", text: "-- source", oldLine: 1 },
    { kind: "addition", text: "++ source", newLine: 1 },
    { kind: "hunk", text: "Line 11" },
    { kind: "addition", text: "added", newLine: 11 },
    { kind: "annotation", text: "No newline at end of file" },
  ])
})

test("a rename without modified text has no fabricated code rows", () => {
  assert.deepEqual(patchRows("diff --git a/old b/new\nsimilarity index 100%\nrename from old\nrename to new\n"), [])
})

test("combobox keyboard navigation wraps suggestions and handles empty results", () => {
  assert.equal(nextCommitIndex(-1, "ArrowDown", 3), 0)
  assert.equal(nextCommitIndex(-1, "ArrowUp", 3), 2)
  assert.equal(nextCommitIndex(2, "ArrowDown", 3), 0)
  assert.equal(nextCommitIndex(0, "ArrowUp", 3), 2)
  assert.equal(nextCommitIndex(1, "Home", 3), 0)
  assert.equal(nextCommitIndex(1, "End", 3), 2)
  assert.equal(nextCommitIndex(-1, "ArrowDown", 0), -1)
})

test("deleting a file labels its original lines instead of a nonexistent line zero", () => {
  assert.deepEqual(patchRows("@@ -1,2 +0,0 @@\n-first\n-second\n"), [
    { kind: "hunk", text: "Deleted lines 1 to 2" },
    { kind: "deletion", text: "first", oldLine: 1 },
    { kind: "deletion", text: "second", oldLine: 2 },
  ])
})
