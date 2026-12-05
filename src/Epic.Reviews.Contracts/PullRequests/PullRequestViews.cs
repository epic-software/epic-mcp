using System.ComponentModel;

namespace Epic.Reviews.Contracts.PullRequests;

/// <summary>
/// Keeps unavailable provider lists distinguishable from empty repositories in the app.
/// </summary>
public sealed record RepositoryPullRequestCatalog(
    [property: Description("Name of the workspace.")] string WorkspaceName,
    [property: Description("Name of the repository in the workspace.")] string RepositoryName,
    [property: Description("Short key of the repository, or null when it has none.")] string? ShortName,
    [property: Description("Local folder of the repository checkout, or null when unknown.")] string? CheckoutPath,
    [property: Description("ID of the registered repository. Pass it as repositoryId.")] Guid RepositoryId,
    [property: Description("The active pull requests; empty when there are none or the provider could not be read.")] PullRequestSummary[] PullRequests,
    [property: Description("Why the provider could not be read; null when it was read.")] string? LoadError);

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
public sealed record RetainedPullRequestReviewsResponse(
    [property: Description("The retained pull requests, each with its repository ID and provider identity.")] IReadOnlyList<PullRequestReviewReference> Reviews);

/// <summary>
/// Publishes provider observations only after the Reviews use case checks local admission.
/// </summary>
public sealed record PullRequestReviewDetails(
    [property: Description("The pull request summary, marked retained.")] PullRequestSummary Summary,
    [property: Description("Display name of the author.")] string CreatedBy,
    [property: Description("Branch the changes come from.")] string SourceBranch,
    [property: Description("Branch the changes merge into.")] string TargetBranch,
    [property: Description("Description as the provider reports it, or null.")] string? Description,
    [property: Description("What the provider last computed about merging, such as Succeeded, Conflicts, RejectedByPolicy, Queued or NotSet.")] string MergeStatus,
    [property: Description("The commits of the pull request.")] PullRequestCommitDto[] Commits,
    [property: Description("The changed files.")] PullRequestChangeDto[] Changes,
    [property: Description("The reviewers and their votes.")] PullRequestReviewerDto[] Reviewers,
    [property: Description("The policies and checks and their states.")] PullRequestPolicyDto[] Policies,
    [property: Description("Number of open discussion threads.")] int ActiveThreads,
    [property: Description("Number of resolved discussion threads.")] int ResolvedThreads,
    [property: Description("Number of visible comments and replies, without system messages.")] int CommentCount,
    [property: Description("Approvals the target branch requires, or null when unknown.")] int? RequiredApprovals);
