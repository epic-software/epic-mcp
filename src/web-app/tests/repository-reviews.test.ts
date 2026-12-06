import assert from "node:assert/strict"
import { test } from "node:test"

import type { RepositoryReviewCatalog } from "../src/features/reviews/review-contracts.ts"
import { filterRepositoryReviews } from "../src/features/reviews/repository-reviews.ts"

const repositories: RepositoryReviewCatalog[] = [
  {
    loadError: null, repositoryId: "pricing", workspaceName: "Energy", repositoryName: "Pricing service", shortName: "price", checkoutPath: "C:\\Repos\\Pricing",
    pullRequests: [
      { identity: { repository: { provider: "ado", organization: "energy", nativeRepositoryId: "pricing" }, reference: "number:42" }, number: 42, externalReference: null, title: "Fix rounding", createdBy: "Alex Morgan", description: "Use consistent precision.", status: "Active", isDraft: false, webUrl: "https://example.com/pulls/42", observedAtUtc: "2026-11-05T10:00:00Z",
        isLocal: false },
      { identity: { repository: { provider: "ado", organization: "energy", nativeRepositoryId: "pricing" }, reference: "number:7" }, number: 7, externalReference: null, title: "Update dependencies", createdBy: null, description: null, status: "Active", isDraft: null, webUrl: null, observedAtUtc: "2026-11-04T10:00:00Z", isLocal: true },
    ],
  },
  {
    loadError: null, repositoryId: "web", workspaceName: "Energy", repositoryName: "Customer portal", shortName: null, checkoutPath: null,
    pullRequests: [{ identity: { repository: { provider: "alternate", organization: "energy", nativeRepositoryId: "web" }, reference: "external:refs/reviews/ABC" }, number: null, externalReference: "refs/reviews/ABC", title: null, createdBy: null, description: null, status: "Active", isDraft: true, webUrl: null, observedAtUtc: "2026-11-03T10:00:00Z", isLocal: true }],
  },
  { loadError: null, repositoryId: "docs", workspaceName: "Handbook", repositoryName: "Documentation", shortName: "docs", checkoutPath: "C:\\Handbook", pullRequests: [] },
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

test("repository filters combine with search and preserve external and local pull requests", () => {
  assert.deepEqual(filterRepositoryReviews(repositories, "", "pull-requests"), repositories.slice(0, 2))
  assert.deepEqual(filterRepositoryReviews(repositories, "dependencies", "pull-requests")[0].pullRequests, [repositories[0].pullRequests[1]])
  assert.deepEqual(filterRepositoryReviews(repositories, "rounding", "pull-requests")[0].pullRequests, [repositories[0].pullRequests[0]])
  assert.deepEqual(filterRepositoryReviews(repositories, "docs", "pull-requests"), [])
})

test("provider display statuses do not hide active catalog requests from cards, search or filters", () => {
  const [pricing, web] = repositories
  const activeDraft = web.pullRequests[0]
  const requests = [
    { ...pricing.pullRequests[1], status: "open" },
    { ...pricing.pullRequests[0], status: "active" },
    { ...activeDraft, status: null },
  ]
  const catalog = [{ ...pricing, pullRequests: requests }]

  assert.deepEqual(filterRepositoryReviews(catalog, "", "all"), catalog)
  assert.deepEqual(filterRepositoryReviews(catalog, "pricing", "all"), catalog)
  assert.deepEqual(filterRepositoryReviews(catalog, "", "pull-requests"), catalog)
  for (const [query, request] of [["dependencies", requests[0]], ["#42", requests[1]], ["reviews/abc", requests[2]]] as const)
    assert.deepEqual(filterRepositoryReviews(catalog, query, "pull-requests")[0].pullRequests, [request])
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
