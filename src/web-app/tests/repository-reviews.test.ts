import assert from "node:assert/strict"
import { test } from "node:test"

import type { WorkspaceReviewRepository } from "../src/lib/workspace-gateway.ts"
import { filterRepositoryReviews } from "../src/viewmodels/repository-reviews.ts"

const repositories: WorkspaceReviewRepository[] = [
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

test("only active requests appear in repository matches, pull request searches and the active filter", () => {
  const [pricing, web] = repositories
  const activeDraft = web.pullRequests[0]
  const closedRequests = [
    { ...pricing.pullRequests[1], status: "Completed" },
    { ...pricing.pullRequests[0], number: 8, title: "Old fix", status: "Abandoned" },
    { ...activeDraft, status: null },
  ]
  const catalog = [
    { ...pricing, pullRequests: closedRequests },
    { ...web, pullRequests: [activeDraft, ...closedRequests.slice(0, 2)] },
  ]

  assert.deepEqual(filterRepositoryReviews(catalog, "", "all"), [{ ...pricing, pullRequests: [] }, web])
  assert.deepEqual(filterRepositoryReviews(catalog, "pricing", "all"), [{ ...pricing, pullRequests: [] }])
  assert.deepEqual(filterRepositoryReviews(catalog, "", "pull-requests"), [web])
  for (const query of ["dependencies", "#7", "old fix", "#8"])
    assert.deepEqual(filterRepositoryReviews(catalog, query, "all"), [])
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
