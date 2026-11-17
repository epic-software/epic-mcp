import assert from "node:assert/strict"
import { test } from "node:test"
import {
  findingIssueBody, findingIssueBodyError, findingIssueIncludesAvailable, findingIssueTitle, findingIssueTitleError,
  issueBodyLimit, issueTitleLimit,
} from "../src/lib/finding-issue.ts"
import type { ConcernContentRevisionViewModel } from "../src/viewmodels/findings.ts"

const content: ConcernContentRevisionViewModel = {
  id: "revision", repositoryId: "repository", title: "Order handler dereferences null", shortDescription: "The handler reads the order before the null check.",
  severity: { label: "High", tone: "high" }, reporter: null, claimRationale: "A missing order crashes the request.", likelihood: null,
  codeExcerpts: [{ id: "primary", path: "src/Orders/Handler.cs", language: "csharp", firstLine: 10, commit: "4f8a2c1",
    lines: ["var id = order.Id; // ping @someone and see #12", "if (order is null) return;"], highlightedLines: [] }],
  chainOfEvents: [{ description: "The dereference comes first.", codeExcerptId: "primary" }],
  reproductionReport: { plan: "Send a request without an order.", runs: null, verification: null },
  citations: [{ title: "Null handling", description: "Team rule", reference: "RULE-7", url: "https://example.test/rules/7" }],
}
const all = { reproduction: true, code: true, documentation: true }
const none = { reproduction: false, code: false, documentation: false }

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

test("the suggested text states the concern and the severity, and adds only the chosen sections", () => {
  assert.equal(findingIssueBody(content, none),
    "The handler reads the order before the null check.\n\nA missing order crashes the request.\n\n**Severity:** High")
  const body = findingIssueBody(content, all)
  assert.match(body, /### Related code\n\n`src\/Orders\/Handler\.cs` \(lines 10-11\) at `4f8a2c1`: The dereference comes first\./)
  assert.match(body, /### Reproduction steps\n\nSend a request without an order\./)
  assert.match(body, /### Documentation references\n\n- \[Null handling\]\(https:\/\/example\.test\/rules\/7\): Team rule/)
  assert.equal(findingIssueBody({ ...content, claimRationale: content.shortDescription }, none),
    "The handler reads the order before the null check.\n\n**Severity:** High")
})

test("quoted code sits inside a fence, so a mention or an issue number in source text links nothing", () => {
  const body = findingIssueBody(content, { ...none, code: true })
  assert.ok(body.endsWith("```csharp\nvar id = order.Id; // ping @someone and see #12\nif (order is null) return;\n```"))
  assert.equal(body.split("@someone").length, 2)
})

test("a fence is longer than any run of backticks in the code it holds", () => {
  const body = findingIssueBody({ ...content, codeExcerpts: [{ ...content.codeExcerpts![0], language: "not a language!", lines: ["```", "inside", "````"] }] },
    { ...none, code: true })
  assert.ok(body.endsWith("`````\n```\ninside\n````\n`````"))
})

test("only sections the revision has can be included", () => {
  assert.deepEqual(findingIssueIncludesAvailable(content), all)
  assert.deepEqual(findingIssueIncludesAvailable({ ...content, codeExcerpts: null, citations: [], reproductionReport: { plan: " ", runs: null, verification: null } }), none)
})
