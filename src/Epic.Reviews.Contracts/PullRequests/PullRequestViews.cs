namespace Epic.Reviews.Contracts.PullRequests;

/// <summary>
/// Keeps unavailable provider lists distinguishable from empty repositories in the app.
/// </summary>
/// <param name="WorkspaceName">Name of the workspace.</param>
/// <param name="RepositoryName">Name of the repository in the workspace.</param>
/// <param name="ShortName">Short key of the repository, or null when it has none.</param>
/// <param name="CheckoutPath">Local folder of the repository checkout, or null when unknown.</param>
/// <param name="RepositoryId">ID of the registered repository.</param>
/// <param name="PullRequests">The active pull requests; empty when there are none or the provider could not be read.</param>
/// <param name="LoadError">Why the provider could not be read; null when it was read.</param>
public sealed record RepositoryPullRequestCatalog(
    string WorkspaceName,
    string RepositoryName,
    string? ShortName,
    string? CheckoutPath,
    Guid RepositoryId,
    PullRequestSummary[] PullRequests,
    string? LoadError);

/// <summary>
/// Preserves workspace repository scope without exposing retained aggregates.
/// </summary>
public sealed record RepositoryPullRequestDetail(Guid RepositoryId, string RepositoryName, PullRequestReviewDetails Details)
{
    /// <summary>Whether the provider selected for this detail has a configured worktree head reader.</summary>
    public bool ProviderCanOpenWorktree { get; init; }
}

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
/// <param name="Summary">The pull request summary, marked retained.</param>
/// <param name="CreatedBy">Display name of the author.</param>
/// <param name="SourceBranch">Branch the changes come from.</param>
/// <param name="TargetBranch">Branch the changes merge into.</param>
/// <param name="Description">Description as the provider reports it, or null.</param>
/// <param name="MergeStatus">What the provider last computed about merging, such as Succeeded, Conflicts, RejectedByPolicy, Queued or NotSet.</param>
/// <param name="Commits">The commits of the pull request.</param>
/// <param name="Changes">The changed files.</param>
/// <param name="Reviewers">The reviewers and their votes.</param>
/// <param name="Policies">The policies and checks and their states.</param>
/// <param name="ActiveThreads">Number of open discussion threads.</param>
/// <param name="ResolvedThreads">Number of resolved discussion threads.</param>
/// <param name="CommentCount">Number of visible comments and replies, without system messages.</param>
/// <param name="RequiredApprovals">Approvals the target branch requires, or null when unknown.</param>
public sealed record PullRequestReviewDetails(
    PullRequestSummary Summary,
    string CreatedBy,
    string SourceBranch,
    string TargetBranch,
    string? Description,
    string MergeStatus,
    PullRequestCommitDto[] Commits,
    PullRequestChangeDto[] Changes,
    PullRequestReviewerDto[] Reviewers,
    PullRequestPolicyDto[] Policies,
    int ActiveThreads,
    int ResolvedThreads,
    int CommentCount,
    int? RequiredApprovals);
