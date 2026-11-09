using Epic.Contracts;

namespace Epic.Labs.Workspace;

/// <summary>Scopes detail reads to an explicitly retained local review.</summary>
internal sealed record RepositoryPullRequestDetail(string RepositoryId, string RepositoryName, PullRequestReviewDetails Details);

/// <summary>Projects provider review evidence without giving the app authority over merge decisions.</summary>
internal sealed record PullRequestReviewDetails(RepositoryPullRequestSummary Summary, string CreatedBy, string SourceBranch,
    string TargetBranch, string? Description, string MergeStatus, PullRequestCommit[] Commits, PullRequestChange[] Changes,
    PullRequestReviewer[] Reviewers, PullRequestPolicy[] Policies, int ActiveThreads, int ResolvedThreads, int CommentCount, int? RequiredApprovals);
