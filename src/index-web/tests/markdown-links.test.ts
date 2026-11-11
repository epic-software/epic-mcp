import assert from "node:assert/strict"
import { test } from "node:test"
import { externalMarkdownUrl } from "../src/markdown-links.ts"

test("Markdown citations admit HTTP and HTTPS URLs with their path, query and fragment", () => {
  for (const href of ["https://example.com/research?q=testing#results", "http://example.com:8080/report"])
    assert.equal(externalMarkdownUrl(href), href)
})

test("document fragments retain native navigation without a host link request", () => {
  for (const href of ["#", "#results", "#part%202"])
    assert.equal(externalMarkdownUrl(href), null)
})

test("unsupported schemes and relative destinations cannot navigate the app frame", () => {
  for (const href of ["javascript:alert(1)", "data:text/html,hello", "file:///report.md", "mailto:reader@example.com", "/report", "//example.com", "report.md", ""])
    assert.throws(() => externalMarkdownUrl(href))
})
