import assert from "node:assert/strict"
import { test } from "node:test"
import {
  findingIssueBody, findingIssueBodyError, findingIssueTitle, findingIssueTitleError,
  issueBodyLimit, issueTitleLimit,
} from "../src/features/reviews/finding-issue.ts"
import type { ConcernContentRevisionViewModel } from "../src/features/reviews/findings.ts"

const content: ConcernContentRevisionViewModel = {
  id: "revision", repositoryId: "repository", title: "Order handler dereferences null", shortDescription: "The handler reads the order before the null check.",
  severity: { label: "High", tone: "high" }, reporter: null, claimRationale: "A missing order crashes the request.", likelihood: null,
  codeExcerpts: [{ id: "primary", path: "src/Orders/Handler.cs", language: "csharp", firstLine: 10, commit: "4f8a2c1",
    lines: ["var id = order.Id; // ping @someone and see #12", "if (order is null) return;"], highlightedLines: [] }],
  chainOfEvents: [{ description: "The dereference comes first.", codeExcerptId: "primary" }],
  reproductionReport: { plan: "Send a request without an order.", runs: null, verification: null },
  citations: [{ title: "Null handling", description: "Team rule", reference: "RULE-7", url: "https://example.test/rules/7" }],
}

test("the suggested issue title is one line within the limit", () => {
  assert.equal(findingIssueTitle(content), "Order handler dereferences null")
  assert.equal(findingIssueTitle({ ...content, title: "  First line\r\nsecond\tline  " }), "First line second line")
  assert.equal(findingIssueTitle({ ...content, title: "t".repeat(300) }).length, issueTitleLimit)
})

test("title and text report why they cannot be sent", () => {
  assert.equal(findingIssueTitleError("Fine"), null)
  assert.match(findingIssueTitleError(" ")!, /needs a title/)
  assert.match(findingIssueTitleError("Two\nlines")!, /one line/)
  assert.equal(findingIssueTitleError("t".repeat(issueTitleLimit)), null)
  assert.match(findingIssueTitleError("t".repeat(issueTitleLimit + 1))!, /at most 256/)
  assert.equal(findingIssueBodyError("Fine"), null)
  assert.match(findingIssueBodyError("\n ")!, /needs a text/)
  assert.equal(findingIssueBodyError("b".repeat(issueBodyLimit)), null)
  assert.match(findingIssueBodyError("b".repeat(issueBodyLimit + 1))!, /at most 65536/)
})

test("the suggested body uses the description and distinct rationale", () => {
  assert.equal(findingIssueBody(content), content.shortDescription + "\n\n" + content.claimRationale)
})
