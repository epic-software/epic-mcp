import assert from "node:assert/strict"
import { test } from "node:test"
import { act } from "react"
import { createScope, useDraft } from "@epic/web-ui/scope"
import { renderHook } from "./render-hook.ts"

const text = { label: "Notes", initial: "" }
const trimmed = { label: "Notes", initial: "", dirty: (value: string, initial: string) => value.trim() !== initial.trim() }

test("ending a scope aborts its signal and discards its drafts", () => {
  const scope = createScope()
  const draft = scope.drafts.open("notes", text)
  draft.set("typed")
  assert.equal(scope.signal.aborted, false)
  assert.deepEqual(scope.drafts.dirty(), [{ key: "notes", label: "Notes" }])

  scope.end()

  assert.equal(scope.signal.aborted, true)
  assert.deepEqual(scope.drafts.dirty(), [])
  assert.equal(draft.get(), "")
  assert.equal(draft.dirty(), false)
})

test("an ended scope ignores late writes and holds nothing new", () => {
  const scope = createScope()
  const before = scope.drafts.open("notes", text)
  scope.end()

  before.set("late")
  before.rebase("a late baseline")
  const after = scope.drafts.open("notes", text)
  after.set("later")
  after.rebase("a later baseline")
  const release = scope.drafts.adopt("issue", { label: "Issue", dirty: () => true, clear() {} })
  release()

  assert.equal(before.get(), "")
  assert.equal(after.get(), "")
  assert.deepEqual(scope.drafts.dirty(), [])
})

test("a scope keeps one store per key until it ends", () => {
  const scope = createScope()
  let made = 0
  const create = (owner: unknown) => ({ id: ++made, owner })

  const first = scope.store("feed", create)
  assert.equal(scope.store("feed", create), first)
  assert.equal(first.owner, scope)
  assert.notEqual(scope.store("catalog", create), first)

  scope.end()
  assert.notEqual(scope.store("feed", create), first)
  assert.notEqual(scope.store("feed", create), scope.store("feed", create))
})

test("a scope made from a parent ends with it, and its own end leaves the parent alone", () => {
  const launch = createScope()
  const first = createScope(launch)
  const second = createScope(launch)
  const kept = launch.drafts.open("settings", text)
  kept.set("global")
  second.drafts.open("steps", text).set("typed")

  first.end()
  assert.equal(launch.signal.aborted, false)
  assert.equal(second.signal.aborted, false)
  assert.equal(kept.get(), "global")

  launch.end()
  assert.equal(second.signal.aborted, true)
  assert.deepEqual(second.drafts.dirty(), [])
  assert.equal(createScope(launch).signal.aborted, true)
})

test("a draft without a rule is a draft by presence", () => {
  const { drafts } = createScope()
  const editor = drafts.open<string[] | null>("steps", { label: "Designer", initial: null })
  assert.equal(editor.dirty(), false)
  assert.equal(editor.get(), null)

  editor.set([])
  assert.equal(editor.dirty(), true)
  editor.set(null)
  assert.equal(editor.dirty(), true, "an untouched open editor is still a draft")

  editor.clear()
  assert.equal(editor.dirty(), false)
  assert.equal(editor.get(), null)
})

test("a draft with a rule is a draft by comparison, and keeps a value that is not one", () => {
  const { drafts } = createScope()
  const draft = drafts.open("notes", trimmed)

  draft.set("  ")
  assert.equal(draft.get(), "  ")
  assert.equal(draft.dirty(), false)
  assert.deepEqual(drafts.dirty(), [])

  draft.set(current => `${current}typed`)
  assert.equal(draft.get(), "  typed")
  assert.equal(draft.dirty(), true)
})

test("rebase moves the baseline under an unchanged draft and keeps a changed one", () => {
  const { drafts } = createScope()
  const unchanged = drafts.open("unchanged", trimmed)
  const changed = drafts.open("changed", trimmed)
  unchanged.set(" ")
  changed.set("typed")

  unchanged.rebase("saved elsewhere")
  changed.rebase("saved elsewhere")

  assert.equal(unchanged.get(), "saved elsewhere")
  assert.equal(unchanged.dirty(), false)
  assert.equal(changed.get(), "typed")
  assert.equal(changed.dirty(), true)

  changed.clear()
  assert.equal(changed.get(), "saved elsewhere", "a cleared draft reads the moved baseline")
})

test("a draft that matches the new baseline stops being a draft", () => {
  const { drafts } = createScope()
  const draft = drafts.open("notes", trimmed)
  draft.set("typed")

  draft.rebase(" typed ")

  assert.equal(draft.dirty(), false)
  assert.equal(draft.get(), " typed ")
  assert.deepEqual(drafts.dirty(), [])
})

test("opening a key again returns the same draft with the label, the page, the rule and the baseline of the first open", () => {
  const { drafts } = createScope()
  const first = drafts.open("notes", { ...trimmed, href: "#/notes" })
  first.set("typed")

  const again = drafts.open("notes", { label: "Other", initial: "other", href: "#/other", dirty: () => false })

  assert.equal(again, first)
  assert.equal(again.get(), "typed")
  assert.deepEqual(drafts.dirty(), [{ key: "notes", label: "Notes", href: "#/notes" }])
  again.set("  ")
  assert.deepEqual(drafts.dirty(), [], "blank input is no draft by the rule of the first open")
  again.clear()
  assert.equal(first.get(), "")
  assert.deepEqual(drafts.dirty(), [])
})

test("a discard by key calls the clear of an adopted draft, and lists the draft for as long as it says it is one", () => {
  const { drafts } = createScope()
  let cleared = 0
  // A site that reports from component state adopts a draft that the scope cannot clear.
  drafts.adopt("reported:1", { label: "Reviews comment", dirty: () => true, clear() { cleared++ } })

  drafts.discard("reported:1")

  assert.equal(cleared, 1)
  assert.deepEqual(drafts.dirty(), [{ key: "reported:1", label: "Reviews comment" }])
})

test("dirty lists each unsaved draft with its label and page, in the same tick as every change", () => {
  const { drafts } = createScope()
  const settings = drafts.open("settings:reviews", { ...trimmed, label: "Settings", href: "#/workspace/settings" })
  const steps = drafts.open("steps", { label: "Designer", initial: null as string | null })
  assert.deepEqual(drafts.dirty(), [])

  settings.set("typed")
  steps.set("first step")
  assert.deepEqual(drafts.dirty(), [
    { key: "settings:reviews", label: "Settings", href: "#/workspace/settings" },
    { key: "steps", label: "Designer" },
  ])

  settings.clear()
  assert.deepEqual(drafts.dirty(), [{ key: "steps", label: "Designer" }])
  steps.clear()
  assert.deepEqual(drafts.dirty(), [])
})

test("discard drops one draft and leaves the others", () => {
  const { drafts } = createScope()
  const first = drafts.open("first", text)
  const second = drafts.open("second", text)
  first.set("one")
  second.set("two")

  drafts.discard("first")
  drafts.discard("missing")

  assert.equal(first.get(), "")
  assert.equal(second.get(), "two")
  assert.deepEqual(drafts.dirty(), [{ key: "second", label: "Notes" }])
})

test("an adopted draft reports its own content, clears itself on discard and at the end, and can be released", () => {
  const scope = createScope()
  const issue = { title: "", cleared: 0 }
  const adopted = { label: "Reviews issue", href: "#/workspace/review", dirty: () => issue.title !== "", clear() { issue.title = ""; issue.cleared++ } }
  const release = scope.drafts.adopt("issue:1", adopted)
  assert.deepEqual(scope.drafts.dirty(), [])

  issue.title = "typed"
  assert.deepEqual(scope.drafts.dirty(), [{ key: "issue:1", label: "Reviews issue", href: "#/workspace/review" }])
  scope.drafts.discard("issue:1")
  assert.deepEqual(scope.drafts.dirty(), [])
  assert.equal(issue.cleared, 1)

  issue.title = "typed again"
  release()
  assert.deepEqual(scope.drafts.dirty(), [])
  assert.equal(issue.cleared, 1, "a release only stops the listing")

  scope.drafts.adopt("issue:1", adopted)
  scope.end()
  assert.equal(issue.title, "")
  assert.equal(issue.cleared, 2)
})

test("a key names one kind of draft", () => {
  const { drafts } = createScope()
  drafts.open("notes", text)
  drafts.adopt("issue", { label: "Issue", dirty: () => false, clear() {} })

  assert.throws(() => drafts.adopt("notes", { label: "Issue", dirty: () => false, clear() {} }), /value draft/)
  assert.throws(() => drafts.open("issue", text), /adopted draft/)
})

test("a release leaves a later adoption of the same key in place", () => {
  const { drafts } = createScope()
  const stale = drafts.adopt("issue", { label: "Old", dirty: () => true, clear() {} })
  drafts.adopt("issue", { label: "New", dirty: () => true, clear() {} })

  stale()

  assert.deepEqual(drafts.dirty(), [{ key: "issue", label: "New" }])
})

test("useDraft renders the held value, and a second mount finds what the first one left", async () => {
  const scope = createScope()
  const options = { label: "Notes", initial: "" }
  const first = await renderHook(() => useDraft(scope, "notes", options))
  assert.equal(first.current[0], "")

  await act(async () => first.current[1]("typed"))
  assert.equal(first.current[0], "typed")
  assert.equal(first.current[2].dirty(), true)

  const second = await renderHook(() => useDraft(scope, "notes", options))
  assert.equal(second.current[0], "typed")
  await act(async () => second.current[2].clear())
  assert.equal(first.current[0], "")
  assert.equal(second.current[0], "")
})

test("useDraft renders again when only the baseline moves", async () => {
  const scope = createScope()
  const saved = { name: "saved" }
  const hook = await renderHook(() => {
    const [value, , draft] = useDraft(scope, "settings", { label: "Settings", initial: { name: "" },
      dirty: (current: { name: string }, initial: { name: string }) => current.name !== initial.name })
    return { value, dirty: draft.dirty(), draft }
  })
  await act(async () => hook.current.draft.set(saved))
  assert.equal(hook.current.dirty, true)

  await act(async () => hook.current.draft.rebase(saved))

  assert.equal(hook.current.value, saved)
  assert.equal(hook.current.dirty, false)
})
