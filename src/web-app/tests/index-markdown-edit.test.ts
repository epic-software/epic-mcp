import assert from "node:assert/strict"
import { test } from "node:test"
import { applyMarkdownEdit, markdownForTextarea, resolveTextareaEdit } from "../../web-features/knowledge-index/markdown-edit.ts"

test("deleting either adjacent mixed line ending preserves the actual remaining break", () => {
  const previous = "A\r\n\nB"
  const forward = resolveTextareaEdit(previous, "A\nB", {
    before: { start: 1, end: 1 }, after: { start: 1, end: 1 }, inputType: "deleteContentForward",
  })
  const backward = resolveTextareaEdit(previous, "A\nB", {
    before: { start: 3, end: 3 }, after: { start: 2, end: 2 }, inputType: "deleteContentBackward",
  })
  assert.equal(applyMarkdownEdit(previous, forward), "A\nB")
  assert.equal(applyMarkdownEdit(previous, backward), "A\r\nB")
})

test("a selected deletion uses its range even when another range has the same visible result", () => {
  const previous = "A\r\n\nB"
  const first = resolveTextareaEdit(previous, "A\nB", {
    before: { start: 1, end: 2 }, after: { start: 1, end: 1 }, inputType: "deleteByCut",
  })
  const second = resolveTextareaEdit(previous, "A\nB", {
    before: { start: 2, end: 3 }, after: { start: 2, end: 2 }, inputType: "deleteByCut",
  })
  assert.equal(applyMarkdownEdit(previous, first), "A\nB")
  assert.equal(applyMarkdownEdit(previous, second), "A\r\nB")
})

test("editing one line preserves every untouched break and pinned prefix offset", () => {
  const previous = "First\r\nSecond\nThird\rFourth\r\n"
  assert.equal(markdownForTextarea(previous), "First\nSecond\nThird\nFourth\n")
  const result = applyMarkdownEdit(previous, { start: 19, end: 25, text: "Changed" })
  assert.equal(result, "First\r\nSecond\nThird\rChanged\r\n")
  assert.equal(result.indexOf("Third"), previous.indexOf("Third"))
})

test("pins inside replaced text move to its boundary without reordering adjacent pins", () => {
  const previous = "A\r\nBCD"
  const replaced = applyMarkdownEdit(previous, { start: 1, end: 4, text: "X" }, [1, 3, 5, 6])
  assert.deepEqual(replaced, { value: "AXD", offsets: [1, 2, 2, 3] })
  const deleted = applyMarkdownEdit(previous, { start: 1, end: 4, text: "" }, [1, 3, 5, 6])
  assert.deepEqual(deleted, { value: "AD", offsets: [1, 1, 1, 2] })
})

test("closing a gap between a bare CR and LF keeps both breaks and their pin boundaries", () => {
  const previous = "A\rX\nB"
  const next = "A\n\nB"
  const edit = resolveTextareaEdit(previous, next, {
    before: { start: 2, end: 3 }, after: { start: 2, end: 2 }, inputType: "deleteByCut",
  })
  const result = applyMarkdownEdit(previous, edit, [2, 3, 4])
  assert.deepEqual(result, { value: "A\r\n\nB", offsets: [3, 3, 4] })
  assert.equal(markdownForTextarea(result.value), next)
  assert.equal(applyMarkdownEdit(previous, edit), result.value)
})

test("inserting a CR before an untouched LF creates a separate break", () => {
  const result = applyMarkdownEdit("A\rX\nB", { start: 3, end: 3, text: "\n" }, [3, 4])
  assert.deepEqual(result, { value: "A\rX\r\n\nB", offsets: [3, 6] })
  assert.equal(markdownForTextarea(result.value), "A\nX\n\nB")
})

test("a pin advances past a surrogate pair formed by closing an edit gap", () => {
  assert.deepEqual(applyMarkdownEdit("\uD83DX\uDE00", { start: 1, end: 2, text: "" }, [1, 2]),
    { value: "😀", offsets: [2, 2] })
})

test("new breaks inherit a retained style and replacement never rewrites the raw suffix", () => {
  assert.equal(applyMarkdownEdit("First\r\nSecond\nThird", { start: 6, end: 6, text: "New\n" }),
    "First\r\nNew\r\nSecond\nThird")
  assert.equal(applyMarkdownEdit("", { start: 0, end: 0, text: "First\nSecond" }), "First\nSecond")
  assert.equal(applyMarkdownEdit("a\rb", { start: 2, end: 3, text: "B" }), "a\rB")
})

test("replacement text can use its reported data and final caret when the prior selection is collapsed", () => {
  const previous = "A\r\nwrng\nB"
  const edit = resolveTextareaEdit(previous, "A\ncorrect\nB", {
    before: { start: 6, end: 6 }, after: { start: 9, end: 9 }, inputType: "insertReplacementText", data: "correct",
  })
  assert.equal(applyMarkdownEdit(previous, edit), "A\r\ncorrect\nB")
})

test("ambiguous multiline changes without an edit range are rejected instead of changing retained endings", () => {
  assert.throws(() => resolveTextareaEdit("A\r\nB\nC", "X\nB\nY", {
    before: { start: 3, end: 3 }, after: { start: 3, end: 3 }, inputType: "",
  }), /edit range/)
})
