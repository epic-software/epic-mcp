import assert from "node:assert/strict"
import { test } from "node:test"
import { retainPullRequest } from "../src/lib/pull-request-loading.ts"
import { pullRequestDetailFixture } from "./pull-request-detail-fixture.ts"

const summary = pullRequestDetailFixture().summary
const selection = { repositoryId: "checkout", repositoryName: "Repository", summary }

test("retention returns the canonical identity for subsequent independent detail reads", async () => {
  const original = { ...selection, summary: { ...summary, isLocal: false, identity: { ...summary.identity, reference: "external:review/42" } } }
  const retained = await retainPullRequest({
    async reviewPullRequest(repository, identity) {
      assert.equal(repository, "checkout")
      assert.equal(identity.reference, "external:review/42")
      return summary
    },
  }, original)
  assert.deepEqual(retained.summary.identity, summary.identity)
  assert.equal(retained.summary.isLocal, true)
})

test("opening a retained review skips the retention command", async () => {
  const retained = { ...selection, summary: { ...summary, isLocal: true } }
  assert.equal(await retainPullRequest({ async reviewPullRequest() { assert.fail("Already retained") } }, retained), retained)
})
