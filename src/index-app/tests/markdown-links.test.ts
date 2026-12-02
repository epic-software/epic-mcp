import assert from "node:assert/strict"
import { test } from "node:test"
import { externalHttpUrl } from "../../web-ui/links.mjs"

test("Markdown citations admit HTTP and HTTPS URLs with their path, query and fragment", () => {
  for (const href of ["https://example.com/research?q=testing#results", "http://example.com:8080/report"])
    assert.equal(externalHttpUrl(href), href)
})

test("document fragments are not sent to the host as external links", () => {
  for (const href of ["#", "#results", "#part%202"])
    assert.equal(externalHttpUrl(href), null)
})

test("unsupported schemes and relative destinations cannot navigate the app frame", () => {
  for (const href of ["javascript:alert(1)", "JaVaScRiPt:alert(1)", "\tjavascript:alert(1)", "data:text/html,hello", "file:///report.md",
    "mailto:reader@example.com", "/report", "//example.com", "report.md", ""])
    assert.equal(externalHttpUrl(href), null)
})
