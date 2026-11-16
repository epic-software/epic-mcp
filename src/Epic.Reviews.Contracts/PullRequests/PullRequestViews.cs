namespace Epic.Reviews.Contracts.PullRequests;

/// <summary>
/// Keeps unavailable provider lists distinguishable from empty repositories in the app.
/// </summary>
public sealed record RepositoryPullRequestCatalog(string WorkspaceName, string RepositoryName, string? ShortName,
    string? CheckoutPath, Guid RepositoryId, PullRequestSummary[] PullRequests, string? LoadError);

/// <summary>
/// Preserves workspace repository scope without exposing retained aggregates.
/// </summary>
public sealed record RepositoryPullRequestDetail(Guid RepositoryId, string RepositoryName, PullRequestReviewDetails Details);

/// <summary>
/// Answers the catalog tool with one entry per registered repository of the workspace.
/// </summary>
/// <param name="Repositories">The repositories with their active pull requests, or with the reason the provider could not be read.</param>
public sealed record RepositoryPullRequestCatalogResponse(IReadOnlyList<RepositoryPullRequestCatalog> Repositories);

/// <summary>
/// Answers the list tool with the pull requests retained for review in the workspace.
/// </summary>
/// <param name="Reviews">The retained review identities, qualified by repository.</param>
public sealed record RetainedPullRequestReviewsResponse(IReadOnlyList<PullRequestReviewReference> Reviews);

/// <summary>
/// Publishes provider observations only after the Reviews use case checks local admission.
/// </summary>
public sealed record PullRequestReviewDetails(PullRequestSummary Summary, string CreatedBy, string SourceBranch,
    string TargetBranch, string? Description, string MergeStatus, PullRequestCommitDto[] Commits, PullRequestChangeDto[] Changes,
    PullRequestReviewerDto[] Reviewers, PullRequestPolicyDto[] Policies, int ActiveThreads, int ResolvedThreads, int CommentCount, int? RequiredApprovals);
