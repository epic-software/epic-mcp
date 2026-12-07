using System.ComponentModel;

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
/// <param name="Id">Git commit SHA.</param>
/// <param name="Author">Name of the commit author.</param>
/// <param name="Comment">The commit message.</param>
public sealed record PullRequestCommitDto(string Id, string Author, string Comment);

/// <summary>
/// Keeps missing line counts distinct from zero changes.
/// </summary>
/// <param name="Path">File path relative to the repository root.</param>
/// <param name="ChangeType">How the file changed: Add, Edit, Delete, Rename or Copy, or several of them separated by commas.</param>
/// <param name="AddedLines">Lines added, or null when the provider does not say.</param>
/// <param name="ModifiedLines">Lines modified, or null when the provider does not say.</param>
/// <param name="RemovedLines">Lines removed, or null when the provider does not say.</param>
/// <param name="WebUrl">Address of the file change at the provider, or null.</param>
/// <param name="OriginalPath">Previous path of a renamed or copied file, or null.</param>
public sealed record PullRequestChangeDto(
    string Path,
    string ChangeType,
    int? AddedLines,
    int? ModifiedLines,
    int? RemovedLines,
    string? WebUrl = null,
    string? OriginalPath = null);

/// <summary>
/// Preserves reviewer votes and required participation as separate provider facts.
/// </summary>
/// <param name="DisplayName">Name of the reviewer.</param>
/// <param name="IsRequired">Whether the reviewer is required, or null when unknown.</param>
/// <param name="Vote">The vote: 10 approved, 5 approved with suggestions, 0 none, -5 waiting for the author, -10 rejected.</param>
public sealed record PullRequestReviewerDto(string DisplayName, bool? IsRequired, int Vote);

/// <summary>
/// Distinguishes blocking policies from advisory checks.
/// </summary>
/// <param name="Name">The name the provider or the connector gives the policy.</param>
/// <param name="Status">The state of the policy, in the words of <see cref="PolicyStatuses"/> where they fit.</param>
/// <param name="IsBlocking">Whether the pull request cannot be merged until the policy is satisfied.</param>
/// <param name="Note">A short reason that goes with the status, or <see langword="null"/>.</param>
public sealed record PullRequestPolicyDto(string Name, string Status, bool IsBlocking, string? Note = null);
