import assert from "node:assert/strict"
import { test } from "node:test"
import { mergeReviewMembership } from "../src/features/reviews/review-membership.ts"
import type { RepositoryReviewCatalog } from "../src/features/reviews/review-contracts.ts"

test("review membership requires the checkout and every part of the provider identity", () => {
  const identity = { repository: { provider: "ado", organization: "team", nativeRepositoryId: "repo" }, reference: "number:42" }
  const pull = { identity, isLocal: false } as RepositoryReviewCatalog["pullRequests"][number]
  const identities = [
    identity,
    { ...identity, repository: { ...identity.repository, provider: "other" } },
    { ...identity, repository: { ...identity.repository, organization: "other" } },
    { ...identity, repository: { ...identity.repository, nativeRepositoryId: "other" } },
    { ...identity, reference: "external:42" },
  ]
  const repositories = ["checkout", "other"].map(repositoryId => ({
    repositoryId, pullRequests: identities.map(identity => ({ ...pull, identity })),
  })) as RepositoryReviewCatalog[]
  const merged = mergeReviewMembership(repositories, [{ repositoryId: "checkout", identity }])
  assert.deepEqual(merged[0].pullRequests.map(pull => pull.isLocal), [true, false, false, false, false])
  assert(merged[1].pullRequests.every(pull => !pull.isLocal))
  assert(repositories[0].pullRequests.every(pull => !pull.isLocal))
})

test("a catalog without Findings membership clears stale local status", () => {
  const repositories = [{ repositoryId: "repo", pullRequests: [{
    identity: { repository: { provider: "ado", organization: "team", nativeRepositoryId: "repo" }, reference: "number:42" }, isLocal: true,
  }] }] as RepositoryReviewCatalog[]
  assert.equal(mergeReviewMembership(repositories, [])[0].pullRequests[0].isLocal, false)
})
