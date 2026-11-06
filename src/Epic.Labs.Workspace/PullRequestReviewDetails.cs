namespace Epic.Labs.Workspace;

/// <summary>Scopes detail reads to an explicitly retained local review.</summary>
internal sealed record RepositoryPullRequestDetail(string RepositoryId, string RepositoryName, PullRequestReviewDetails Details);

/// <summary>Projects provider review evidence without giving the app authority over merge decisions.</summary>
internal sealed record PullRequestReviewDetails(RepositoryPullRequestSummary Summary, string CreatedBy, string SourceBranch,
    string TargetBranch, string? Description, string MergeStatus, PullRequestReviewCommit[] Commits, PullRequestReviewChange[] Changes,
    PullRequestReviewReviewer[] Reviewers, PullRequestReviewPolicy[] Policies, int ActiveThreads, int ResolvedThreads, int? RequiredApprovals);

/// <summary>Preserves commit identity and its authored explanation.</summary>
internal sealed record PullRequestReviewCommit(string Id, string Author, string Comment);
/// <summary>Keeps missing line counts distinct from zero changes.</summary>
internal sealed record PullRequestReviewChange(string Path, string ChangeType, int? AddedLines, int? ModifiedLines, int? RemovedLines);
/// <summary>Preserves reviewer votes and required participation as separate provider facts.</summary>
internal sealed record PullRequestReviewReviewer(string DisplayName, bool IsRequired, int Vote);
/// <summary>Distinguishes blocking policies from advisory checks.</summary>
internal sealed record PullRequestReviewPolicy(string Name, string Status, bool IsBlocking);
