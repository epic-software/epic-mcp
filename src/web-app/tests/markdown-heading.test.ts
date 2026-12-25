import assert from "node:assert/strict"
import { createRequire } from "node:module"
import test from "node:test"
import { cleanMarkdown, documentTitle } from "../../web-features/knowledge-index/document-title.ts"
import { firstHeading } from "@epic/web-ui/markdown-heading"

/** The parser that the shared Markdown view has. */
const { marked } = createRequire(import.meta.resolve("@epic/web-ui/markdown-heading"))("marked") as {
  marked: { lexer(markdown: string): { type: string; depth: number; text: string }[] }
}

/** The largest document that Index takes. */
const maximum = 10 * 1024 * 1024
const fill = (text: string, end = "") => text.repeat(Math.ceil(maximum / text.length)).slice(0, maximum - end.length) + end

/** What the parser of the Markdown view calls the first heading of level one. */
function parsed(markdown: string) {
  for (const token of marked.lexer(markdown)) {
    if (token.type === "heading" && token.depth === 1 && token.text.trim()) return token.text.trim()
  }
}

/** Reads a document of the largest size. The bound is far above the time that it needs and far below the wait of a person. */
function title(markdown: string) {
  assert.equal(markdown.length, maximum)
  const started = performance.now()
  const found = documentTitle(cleanMarkdown(markdown))
  const spent = performance.now() - started
  assert.ok(spent < 10_000, "Reading the title took " + Math.round(spent) + " ms.")
  return found
}

test("a document of the largest size has its first heading as title", () => {
  const heading = "\n# Title #\n"
  assert.equal(title(fill("a", heading)), "Title", "one line")
  assert.equal(title(fill("word and ", heading)), "Title", "one line of words")
  assert.equal(title(fill("line of text\n", heading)), "Title", "short lines without a blank line")
  assert.equal(title(fill("(1) 'text'\r\n", heading)), "Title", "short lines that end in a carriage return")
  assert.equal(title(fill("- item\n", heading)), "Title", "a list")
  assert.equal(title(fill("> quote\n", heading)), "Title", "a quote")
  assert.equal(title(fill(">", heading)), "Title", "a line of quote marks")
  assert.equal(title("# Title\n\n" + fill("a").slice(9)), "Title", "a heading above one line")
  assert.equal(title("Title\n===\n" + fill("a").slice(10)), "Title", "an underlined heading above one line")
  assert.equal(title("---\n" + fill("key: value\n", heading).slice(4)), "Title", "front matter that never ends")
  assert.equal(title("---\ntitle: Title\n---\n" + fill("a").slice(21)), "Title", "a title in front matter")
})

test("a document of the largest size without a heading has no title", () => {
  for (const text of ["a", "word and ", "line of text\n", "paragraph\n\n", "a\n***\n", "## Two\n", "\n", "<!-- ", "|a|b|\n|-|-|\n"]) {
    assert.equal(title(fill(text)), undefined, JSON.stringify(text))
  }
})

test("a title in front matter comes before the heading, without its quotes", () => {
  assert.equal(documentTitle("---\ntitle: \"Named: here\"\n---\n# Heading"), "Named: here")
  assert.equal(documentTitle("---\r\nkey: 1\r\ntitle: Named\r\n---\r\n# Heading"), "Named")
  assert.equal(documentTitle("---\nkey: 1\n---\n# Heading"), "Heading")
  assert.equal(documentTitle("---\ntitle:\n---\n# Heading"), "Heading")
  assert.equal(documentTitle("---\ntitle: Open\n\n# Heading"), "Heading")
})

test("the first heading is the one that the Markdown view shows", () => {
  const lines = ["", "", "text", "more", "# One", "## Two", " # Indented", "    # code", "#none", "===", "==", "---", "- item", "  # in item",
    "  text", "1. one", "2. two", "2) b", "> quote", ">", "> # quoted", ">     code", "```", "~~~", "```js", "````", "<div>", "</div>", "<b>x</b>",
    "<br>", "<!-- c", "-->", "<!-- a --> b", "<script>", "</script>", "<?p", "?>", "[a]: /x", "[a]: /x \"t\"", "|a|b|", "|-|-|", "a|b", ":-",
    "***", "- - -", "\ttab", "# T ##", "# T#", "#", "   - n", "+", "* s", "<pre>", "</pre>", "- ", "-", "      far", "# A `b` *c*"]
  let state = 7
  const next = (count: number) => {
    state = (Math.imul(state, 1664525) + 1013904223) >>> 0
    return Math.floor(state / 2 ** 32 * count)
  }
  let headings = 0
  for (let run = 0; run < 40_000; run++) {
    const text = Array.from({ length: 2 + next(7) }, () => lines[next(lines.length)]).join(next(2) ? "\n" : "\r\n")
    const expected = parsed(text)
    if (expected) headings++
    assert.equal(firstHeading(text), expected, JSON.stringify(text))
  }
  assert.ok(headings > 5_000, headings + " of the documents have a heading.")
})
