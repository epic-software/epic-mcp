import assert from "node:assert/strict"
import { test } from "node:test"
import { excerptLineLabel, findingCommentBody, findingCommentPlacement, findingSourceUrl } from "../src/features/reviews/finding-comment.ts"
import { reviewFindings } from "./review-fixtures.ts"

const content = reviewFindings.contentRevisions[0]
const excerpt = content.codeExcerpts![0]
const owner = reviewFindings.findings[0].owner

test("publication uses one captured continuous range and blank lines select a general PR comment", () => {
  const captured = { ...excerpt, commit: "captured-head" }
  assert.deepEqual(findingCommentPlacement(captured, "46-47"), { placement: { path: excerpt.path, startLine: 46, endLine: 47, sourceRevision: "captured-head" }, error: "" })
  assert.equal(findingCommentPlacement(captured, "46").placement?.endLine, 46)
  assert.deepEqual(findingCommentPlacement(undefined, " "), { placement: null, error: "" })
  for (const range of ["0", "47-46", "46, 49", "40-43", "50-99", "9007199254740993"]) {
    const result = findingCommentPlacement(captured, range)
    assert.equal(result.placement, null)
    assert.notEqual(result.error, "")
  }
  assert.notEqual(findingCommentPlacement(excerpt, "46").error, "")
  assert.notEqual(findingCommentPlacement({ ...captured, firstLine: null }, "46").error, "")
})

test("comment preview includes only selected evidence and uses current authored text", () => {
  const all = findingCommentBody(content, "Suggested **comment**", { reproduction: true, code: true, documentation: true })
  assert.match(all, /^Suggested \*\*comment\*\*/)
  assert.match(all, /### Reproduction steps/)
  assert.match(all, /Expect one payment operation/)
  assert.match(all, /### Related code/)
  assert.match(all, /SubmitOrderHandler.cs` \(lines 42-51\)/)
  assert.match(all, /Neither request has saved/)
  assert.match(all, /### Documentation references/)
  assert.equal(findingCommentBody(content, "Only the comment", { reproduction: false, code: false, documentation: false }), "Only the comment")
  assert.equal(findingCommentBody({ ...content, reproductionReport: null, codeExcerpts: null, citations: null }, undefined,
    { reproduction: true, code: true, documentation: true }), content.claimRationale)
  assert.equal(findingCommentBody({ ...content, claimRationale: null }, "", { reproduction: false, code: false, documentation: false }), content.shortDescription)
})

test("a citation becomes a link only for an absolute web address and cannot rewrite the link", () => {
  const citation = content.citations![0]
  const withCitation = (title: string, url: string | null) => findingCommentBody(
    { ...content, citations: [{ ...citation, title, url, description: "" }] }, "Comment", { reproduction: false, code: false, documentation: true })
  assert.equal(withCitation("Design note", "https://example.com/docs/a(b)"),
    "Comment\n\n### Documentation references\n\n- [Design note](https://example.com/docs/a%28b%29)")
  assert.equal(withCitation("Safe](https://example.org) [other", "https://example.com/"),
    "Comment\n\n### Documentation references\n\n- [Safe\\](https://example.org) \\[other](https://example.com/)")
  for (const url of ["javascript:alert(1)", "data:text/html,x", "file:///etc/passwd", "/relative", "not a url"])
    assert.equal(withCitation("Design note", url), `Comment\n\n### Documentation references\n\n- ${citation.reference}`)
  assert.equal(withCitation("Design note", null), `Comment\n\n### Documentation references\n\n- ${citation.reference}`)
})

test("comment line defaults prefer authored highlights and preserve unknown coordinates", () => {
  assert.equal(excerptLineLabel(excerpt), "46-47")
  assert.equal(excerptLineLabel({ ...excerpt, highlightedLineLabel: "44, 46-47" }), "44, 46-47")
  assert.equal(excerptLineLabel({ ...excerpt, highlightedLines: [47] }), "47")
  assert.equal(excerptLineLabel({ ...excerpt, highlightedLines: [], sourceLines: "42-51" }), "42-51")
  assert.equal(excerptLineLabel({ ...excerpt, highlightedLines: [] }), "42-51")
  assert.equal(excerptLineLabel({ ...excerpt, highlightedLines: [], firstLine: null }), "")
  assert.equal(excerptLineLabel(undefined), "")
})

test("source links pin GitHub and Azure DevOps code to the supplied revision and excerpt", () => {
  const github = findingSourceUrl({ ...owner, pullRequestUrl: "https://github.com/example/commerce-api/pull/248" }, excerpt)
  assert.equal(github, "https://github.com/example/commerce-api/blob/4f8a2c1/src/Orders/SubmitOrderHandler.cs#L42-L51")
  for (const host of ["dev.azure.com/example/project", "example.visualstudio.com/project"]) {
    const url = new URL(findingSourceUrl({ ...owner, pullRequestUrl: `https://${host}/_git/commerce-api/pullrequest/248` }, { ...excerpt, commit: "captured-commit" })!)
    assert.equal(url.searchParams.get("version"), "GCcaptured-commit")
    assert.equal(url.searchParams.get("path"), "/src/Orders/SubmitOrderHandler.cs")
    assert.equal(url.searchParams.get("line"), "42")
    assert.equal(url.searchParams.get("lineEnd"), "52")
    assert.doesNotMatch(url.pathname, /pullrequest/)
  }
  const branch = new URL(findingSourceUrl({ ...owner, commit: null, pullRequestUrl: "https://dev.azure.com/example/project/_git/repo/pullrequest/1" }, excerpt)!)
  assert.equal(branch.searchParams.get("version"), "GBfeature/order-processing")
  assert.equal(findingSourceUrl(owner, excerpt), null)
  assert.equal(findingSourceUrl({ ...owner, pullRequestUrl: "not a URL" }, excerpt), null)
  assert.equal(findingSourceUrl({ ...owner, pullRequestUrl: "https://example.com/pull/248" }, excerpt), null)
  assert.equal(findingSourceUrl({ ...owner, pullRequestUrl: "javascript:alert(1)" }, excerpt), null)
  assert.equal(findingSourceUrl(owner, undefined), null)
})
