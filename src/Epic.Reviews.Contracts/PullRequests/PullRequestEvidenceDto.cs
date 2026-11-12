namespace Epic.Reviews.Contracts.PullRequests;

/// <summary>
/// Carries provider evidence independently of Workspace membership and review decisions.
/// The comment count includes visible comments and replies and excludes system messages.
/// </summary>
public sealed record PullRequestEvidenceDto(string CreatedBy, string SourceBranch, string TargetBranch,
    string? Description, string MergeStatus, PullRequestCommitDto[] Commits, PullRequestChangeDto[] Changes,
    PullRequestReviewerDto[] Reviewers, PullRequestPolicyDto[] Policies, int ActiveThreads, int ResolvedThreads, int CommentCount, int? RequiredApprovals);

/// <summary>
/// Preserves commit identity and its authored explanation.
/// </summary>
public sealed record PullRequestCommitDto(string Id, string Author, string Comment);

/// <summary>
/// Keeps missing line counts distinct from zero changes.
/// </summary>
public sealed record PullRequestChangeDto(string Path, string ChangeType, int? AddedLines, int? ModifiedLines, int? RemovedLines,
    string? WebUrl = null, string? OriginalPath = null);

/// <summary>
/// Preserves reviewer votes and required participation as separate provider facts.
/// </summary>
public sealed record PullRequestReviewerDto(string DisplayName, bool? IsRequired, int Vote);

/// <summary>
/// Distinguishes blocking policies from advisory checks.
/// </summary>
public sealed record PullRequestPolicyDto(string Name, string Status, bool IsBlocking);
