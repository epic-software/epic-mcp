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
/// Publishes provider observations only after the Reviews use case checks local admission.
/// </summary>
public sealed record PullRequestReviewDetails(PullRequestSummary Summary, string CreatedBy, string SourceBranch,
    string TargetBranch, string? Description, string MergeStatus, PullRequestCommitDto[] Commits, PullRequestChangeDto[] Changes,
    PullRequestReviewerDto[] Reviewers, PullRequestPolicyDto[] Policies, int ActiveThreads, int ResolvedThreads, int CommentCount, int? RequiredApprovals);
