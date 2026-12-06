import type { PullRequestReviewDetails } from "../src/features/reviews/review-contracts.ts"

export function pullRequestDetailFixture(): PullRequestReviewDetails {
  return {
    summary: { identity: { repository: { provider: "ado", organization: "example", nativeRepositoryId: "repo" }, reference: "number:42" }, number: 42, externalReference: null, title: "Improve request handling", createdBy: "Nikola Cace", description: "Improve validation and keep the request workflow clear.", status: "Active", isDraft: false, webUrl: "https://dev.azure.com/example/Project/_git/Repository/pullrequest/42", observedAtUtc: "2026-11-05T10:00:00Z", isLocal: true },
    createdBy: "Nikola Cace", sourceBranch: "feature/request-handling", targetBranch: "main", description: "Improve validation and keep the request workflow clear.", mergeStatus: "Succeeded",
    requiredApprovals: 2, activeThreads: 0, resolvedThreads: 3, commentCount: 4,
    commits: [{ id: "fba337b6e9f44b7519e154f1a03e79a4452dcbee", author: "Nikola Cace", comment: "Improve request validation" }],
    changes: [
      { path: "/src/RequestHandler.cs", changeType: "Edit", addedLines: 74, modifiedLines: 24, removedLines: 14 },
      { path: "/src/RequestValidator.cs", changeType: "Edit", addedLines: 32, modifiedLines: 12, removedLines: 8 },
      { path: "/tests/RequestHandlerTests.cs", changeType: "Add", addedLines: 28, modifiedLines: 0, removedLines: 0 },
    ],
    reviewers: [{ displayName: "Eric de Maar", isRequired: false, vote: 10 }, { displayName: "Ruben Franquinet", isRequired: true, vote: 0 }],
    policies: ["Build", "Unit tests", "Architecture", "Security"].map(name => ({ name, status: "Approved", isBlocking: true })),
  }
}

