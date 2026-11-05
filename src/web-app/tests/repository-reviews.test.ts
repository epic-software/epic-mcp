import assert from "node:assert/strict"
import { test } from "node:test"

import type { WorkspaceReviewRepository } from "../src/lib/workspace-gateway.ts"
import { filterRepositoryReviews } from "../src/viewmodels/repository-reviews.ts"

const repositories: WorkspaceReviewRepository[] = [
  {
    repositoryId: "pricing", workspaceName: "Energy", repositoryName: "Pricing service", shortName: "price", checkoutPath: "C:\\Repos\\Pricing",
    pullRequests: [
      { number: 42, externalReference: null, title: "Fix rounding", status: "Active", isDraft: false, webUrl: "https://example.com/pulls/42", observedAtUtc: "2026-11-05T10:00:00Z",
        findings: [{ id: "finding-1", displayId: "F1", title: "Lost precision", description: "Rounding removes a significant digit.", severity: "High" }] },
      { number: 7, externalReference: null, title: "Update dependencies", status: "Completed", isDraft: null, webUrl: null, observedAtUtc: "2026-11-04T10:00:00Z", findings: [] },
    ],
  },
  {
    repositoryId: "web", workspaceName: "Energy", repositoryName: "Customer portal", shortName: null, checkoutPath: null,
    pullRequests: [{ number: null, externalReference: "refs/reviews/ABC", title: null, status: null, isDraft: true, webUrl: null, observedAtUtc: "2026-11-03T10:00:00Z", findings: [] }],
  },
  { repositoryId: "docs", workspaceName: "Handbook", repositoryName: "Documentation", shortName: "docs", checkoutPath: "C:\\Handbook", pullRequests: [] },
]

test("repository search includes names, short keys, workspaces and checkout paths without hiding their pull requests", () => {
  assert.deepEqual(filterRepositoryReviews(repositories, "  ", "all"), repositories)
  for (const query of [" PRICING service ", "PRICE", "c:\\repos\\pricing"])
    assert.deepEqual(filterRepositoryReviews(repositories, query, "all"), [repositories[0]])
  assert.deepEqual(filterRepositoryReviews(repositories, "energy", "all"), repositories.slice(0, 2))
  assert.deepEqual(filterRepositoryReviews(repositories, "docs", "all"), [repositories[2]])
})

test("pull request search keeps its owning checkout and narrows the displayed requests without mutating the catalog", () => {
  const before = structuredClone(repositories)
  for (const query of [" Rounding ", "#42", "42"]) {
    const result = filterRepositoryReviews(repositories, query, "all")
    assert.equal(result.length, 1)
    assert.equal(result[0].repositoryId, "pricing")
    assert.deepEqual(result[0].pullRequests, [repositories[0].pullRequests[0]])
  }
  const external = filterRepositoryReviews(repositories, "reviews/abc", "all")
  assert.deepEqual(external, [repositories[1]])
  assert.deepEqual(repositories, before)
})

test("repository filters combine with search and only count findings in the matching pull requests", () => {
  assert.deepEqual(filterRepositoryReviews(repositories, "", "pull-requests"), repositories.slice(0, 2))
  assert.deepEqual(filterRepositoryReviews(repositories, "", "findings"), [repositories[0]])
  assert.deepEqual(filterRepositoryReviews(repositories, "dependencies", "findings"), [])
  assert.deepEqual(filterRepositoryReviews(repositories, "rounding", "findings")[0].pullRequests, [repositories[0].pullRequests[0]])
  assert.deepEqual(filterRepositoryReviews(repositories, "docs", "pull-requests"), [])
})

test("missing metadata never becomes a search result and unmatched or empty catalogs stay empty", () => {
  for (const query of ["null", "undefined", "missing repository"])
    assert.deepEqual(filterRepositoryReviews(repositories, query, "all"), [])
  assert.deepEqual(filterRepositoryReviews([], "", "all"), [])
})

test("search preserves separate workspace checkouts of the same repository", () => {
  const otherCheckout = { ...repositories[0], workspaceName: "Release", checkoutPath: "D:\\Release\\Pricing" }
  const catalog = [repositories[0], otherCheckout]
  assert.deepEqual(filterRepositoryReviews(catalog, "pricing", "all"), catalog)
  assert.deepEqual(filterRepositoryReviews(catalog, "release", "all"), [otherCheckout])
})
