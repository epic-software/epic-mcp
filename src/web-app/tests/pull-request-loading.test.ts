import assert from "node:assert/strict"
import { test } from "node:test"

import { loadPullRequestDetail } from "../src/features/reviews/pull-request-loading.ts"
import type { WorkspaceReviewGateway } from "../src/features/reviews/review-gateway.ts"
import { pullRequestDetailFixture } from "./pull-request-detail-fixture.ts"

function fixture() {
  const details = pullRequestDetailFixture()
  return { repositoryId: "checkout", repositoryName: "Repository", details }
}

test("external review retrieval waits for retention and reads the returned provider identity with the same cancellation signal", async () => {
  const detail = fixture()
  const requested = { ...detail.details.summary.identity, reference: "external:review/42" }
  const signal = new AbortController().signal
  const calls: string[] = []
  let finishRetention!: (summary: typeof detail.details.summary) => void
  const retained = new Promise<typeof detail.details.summary>(resolve => { finishRetention = resolve })
  const gateway = {
    async reviewPullRequest(repositoryId, identity, cancellation) {
      assert.equal(repositoryId, detail.repositoryId)
      assert.equal(identity, requested)
      assert.equal(cancellation, signal)
      calls.push("retain")
      return retained
    },
    async readPullRequestDetail(repositoryId, identity, cancellation) {
      assert.equal(repositoryId, detail.repositoryId)
      assert.equal(identity, detail.details.summary.identity)
      assert.equal(cancellation, signal)
      calls.push("detail")
      return detail
    },
  } satisfies Pick<WorkspaceReviewGateway, "reviewPullRequest" | "readPullRequestDetail">
  const pending = loadPullRequestDetail(gateway, detail.repositoryId, requested, true, signal)
  assert.deepEqual(calls, ["retain"])
  finishRetention(detail.details.summary)
  assert.equal(await pending, detail)
  assert.deepEqual(calls, ["retain", "detail"])
})

test("local review and direct detail browsing do not retain a pull request", async () => {
  const detail = fixture()
  const signal = new AbortController().signal
  const gateway = {
    async reviewPullRequest() { throw new Error("Browsing must not retain a review.") },
    async readPullRequestDetail(repositoryId, identity, cancellation) {
      assert.equal(repositoryId, detail.repositoryId)
      assert.equal(identity, detail.details.summary.identity)
      assert.equal(cancellation, signal)
      return detail
    },
  } satisfies Pick<WorkspaceReviewGateway, "reviewPullRequest" | "readPullRequestDetail">
  assert.equal(await loadPullRequestDetail(gateway, detail.repositoryId, detail.details.summary.identity, false, signal), detail)
})

test("a provider retention failure reaches the page without attempting detail retrieval", async () => {
  const detail = fixture()
  const failure = new Error("The provider is unavailable.")
  let detailCalls = 0
  const gateway = {
    async reviewPullRequest() { throw failure },
    async readPullRequestDetail() { detailCalls++; return detail },
  }
  await assert.rejects(loadPullRequestDetail(gateway, detail.repositoryId, detail.details.summary.identity, true, new AbortController().signal), error => error === failure)
  assert.equal(detailCalls, 0)
})

test("leaving during retention prevents detail retrieval even when the provider completes after cancellation", async () => {
  const detail = fixture()
  const controller = new AbortController()
  let finishRetention!: (summary: typeof detail.details.summary) => void
  let detailCalls = 0
  const gateway = {
    reviewPullRequest: () => new Promise<typeof detail.details.summary>(resolve => { finishRetention = resolve }),
    async readPullRequestDetail() { detailCalls++; return detail },
  }
  const pending = loadPullRequestDetail(gateway, detail.repositoryId, detail.details.summary.identity, true, controller.signal)
  controller.abort()
  finishRetention(detail.details.summary)
  await assert.rejects(pending, { name: "AbortError" })
  assert.equal(detailCalls, 0)
})

test("an already cancelled page starts neither retention nor detail retrieval", async () => {
  const detail = fixture()
  const controller = new AbortController()
  controller.abort()
  let calls = 0
  const gateway = {
    async reviewPullRequest() { calls++; return detail.details.summary },
    async readPullRequestDetail() { calls++; return detail },
  }
  for (const retain of [true, false])
    await assert.rejects(loadPullRequestDetail(gateway, detail.repositoryId, detail.details.summary.identity, retain, controller.signal), { name: "AbortError" })
  assert.equal(calls, 0)
})
