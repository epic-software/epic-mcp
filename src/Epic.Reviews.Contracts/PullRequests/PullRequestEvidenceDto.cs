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
public sealed record PullRequestCommitDto(
    [property: Description("Git commit SHA.")] string Id,
    [property: Description("Name of the commit author.")] string Author,
    [property: Description("The commit message.")] string Comment);

/// <summary>
/// Keeps missing line counts distinct from zero changes.
/// </summary>
public sealed record PullRequestChangeDto(
    [property: Description("File path relative to the repository root.")] string Path,
    [property: Description("How the file changed: Add, Edit, Delete, Rename or Copy, or several of them separated by commas.")] string ChangeType,
    [property: Description("Lines added, or null when the provider does not say.")] int? AddedLines,
    [property: Description("Lines modified, or null when the provider does not say.")] int? ModifiedLines,
    [property: Description("Lines removed, or null when the provider does not say.")] int? RemovedLines,
    [property: Description("Address of the file change at the provider, or null.")] string? WebUrl = null,
    [property: Description("Previous path of a renamed or copied file, or null.")] string? OriginalPath = null);

/// <summary>
/// Preserves reviewer votes and required participation as separate provider facts.
/// </summary>
public sealed record PullRequestReviewerDto(
    [property: Description("Name of the reviewer.")] string DisplayName,
    [property: Description("Whether the reviewer is required, or null when unknown.")] bool? IsRequired,
    [property: Description("The vote: 10 approved, 5 approved with suggestions, 0 none, -5 waiting for the author, -10 rejected.")] int Vote);

/// <summary>
/// Distinguishes blocking policies from advisory checks.
/// </summary>
/// <param name="Name">The name the provider or the connector gives the policy.</param>
/// <param name="Status">The state of the policy, in the words of <see cref="PolicyStatuses"/> where they fit.</param>
/// <param name="IsBlocking">Whether the pull request cannot be merged until the policy is satisfied.</param>
/// <param name="Note">A short reason that goes with the status, or <see langword="null"/>.</param>
public sealed record PullRequestPolicyDto(
    [property: Description("Name of the policy or check.")] string Name,
    [property: Description("State: Approved, Rejected, Running, Queued, Pending, NotApplicable, Broken, or another provider word.")] string Status,
    [property: Description("Whether the pull request cannot merge until the policy is satisfied.")] bool IsBlocking,
    [property: Description("A short reason that goes with the status, or null.")] string? Note = null);
