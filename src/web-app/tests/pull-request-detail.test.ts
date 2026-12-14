import { resolveReviewLocation } from "./review-route-fixture.ts"
import assert from "node:assert/strict"
import { test } from "node:test"
import { pullRequestDetailFixture } from "./pull-request-detail-fixture.ts"
import { lineTotals, pullRequestHref, pullRequestReviewState, reviewerVote } from "../src/features/reviews/pull-request-detail.ts"
import { repositoriesHref } from "../src/features/workspace/routes.ts"

test("pull request routes preserve provider repository identities and opaque references", () => {
  const { identity } = pullRequestDetailFixture().summary
  const opaque = { repository: { provider: "alternate", organization: "https://code.example/team", nativeRepositoryId: "one/two" }, reference: "external:refs/reviews/42#comment" }
  for (const selected of [identity, opaque]) {
    const href = pullRequestHref("a/b with spaces", selected)
    assert.deepEqual(resolveReviewLocation(href), { page: "pull-request", repositoryId: "a/b with spaces", identity: selected })
  }
  const pullRequests = `${repositoriesHref}/a/pull-requests`
  for (const route of [
    `${pullRequests}/42`,
    `${repositoriesHref}/%E0%A4%A/pull-requests/ado/team/repo/ref`,
    `${repositoriesHref}//pull-requests/ado/team/repo/ref`,
    `${pullRequests}/ado/team/%20/ref`,
    `${pullRequests}/ado/team/repo/%20%09`,
    `${pullRequestHref("a", identity)}/extra`,
  ])
    assert.equal(resolveReviewLocation(route), undefined, route)
})

test("required reviewer decisions remain pending even when every check has passed", () => {
  const detail = pullRequestDetailFixture()
  const state = pullRequestReviewState(detail)
  assert.equal(state.approved, 1)
  assert.equal(state.passed, 4)
  assert.equal(state.title, "1 more approval needed")
  assert.match(state.message, /Ruben Franquinet/)
  detail.requiredApprovals = 1
  assert.equal(pullRequestReviewState(detail).title, "Required review pending")
  detail.reviewers[1].vote = 5
  assert.equal(pullRequestReviewState(detail).title, "Review requirements satisfied")
})

test("draft closure conflicts rejection and pending checks cannot claim requirements are satisfied", () => {
  const detail = pullRequestDetailFixture()
  detail.reviewers[1].vote = 10
  detail.policies[0].status = "Running"
  assert.equal(pullRequestReviewState(detail).title, "Required checks pending")
  detail.policies[0].status = "Approved"
  detail.mergeStatus = "Conflicts"
  assert.equal(pullRequestReviewState(detail).title, "Merge conflicts need attention")
  detail.mergeStatus = "Succeeded"
  detail.reviewers[0].vote = -10
  assert.equal(pullRequestReviewState(detail).title, "Changes requested")
  detail.summary.isDraft = true
  assert.equal(pullRequestReviewState(detail).title, "Draft pull request")
  detail.summary.status = "Completed"
  assert.equal(pullRequestReviewState(detail).title, "Pull request completed")
})

test("missing diff counts remain unknown in totals and zero-file requests have zero totals", () => {
  const detail = pullRequestDetailFixture()
  assert.deepEqual(lineTotals(detail.changes), { added: 134, modified: 36, removed: 22 })
  detail.changes[0].addedLines = null
  assert.deepEqual(lineTotals(detail.changes), { added: null, modified: 36, removed: 22 })
  assert.deepEqual(lineTotals([]), { added: 0, modified: 0, removed: 0 })
  assert.deepEqual([-10, -5, 0, 5, 10].map(reviewerVote), ["Rejected", "Waiting for author", "Pending", "Approved with suggestions", "Approved"])
})

test("unknown merge evaluation stays pending and optional policies do not block a known successful merge", () => {
  const detail = pullRequestDetailFixture()
  detail.reviewers[1].vote = 10
  detail.mergeStatus = "Queued"
  assert.equal(pullRequestReviewState(detail).tone, "neutral")
  detail.mergeStatus = "Succeeded"
  detail.policies.push({ name: "Advisory", status: "Rejected", isBlocking: false })
  assert.equal(pullRequestReviewState(detail).tone, "success")
})
