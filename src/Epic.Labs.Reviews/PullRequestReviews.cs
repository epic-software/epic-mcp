using Epic.Configuration;
using Epic.Providers.Contracts.Git;
using Epic.Providers.Contracts.PullRequests;
using Epic.Labs.Reviews.Contracts;
using Epic.Labs.Workspace.Contracts;
using Epic.Labs.Reviews.Domain.PullRequests;

namespace Epic.Labs.Reviews;

/// <summary>
/// Owns admission and access rules for durable pull request reviews.
/// </summary>
internal sealed class PullRequestReviews(IWorkspaceCatalog catalog, IRepositoryReviewStore store,
    IGitOriginQueryService origins, IPullRequestQueryService pullRequests)
{
    /// <summary>Lets callers join membership without obtaining retained domain state.</summary>
    internal Task<PullRequestReviewReference[]> ListAsync(Guid workspaceId, CancellationToken token) =>
        store.ListAsync(workspaceId, token);

    /// <summary>Rechecks provider identity before committing explicit review intent.</summary>
    internal async Task<PullRequestSummary> ReviewAsync(Guid workspaceId, string repositoryId, PullRequestLocatorDto identity, CancellationToken token)
    {
        token.ThrowIfCancellationRequested();
        var scope = Resolve(workspaceId, repositoryId, token);
        var origin = await origins.GetOriginAsync(scope.CheckoutPath, token);
        var preview = await pullRequests.GetAsync(origin, identity, token);
        var pull = Admit(identity, preview.Observation);
        await store.RetainAsync(workspaceId, repositoryId, pull, token);
        return Summary(preview.Observation, preview.Description);
    }

    /// <summary>Requires a retained review before retrieving provider evidence.</summary>
    internal async Task<RepositoryPullRequestDetail> DetailAsync(Guid workspaceId, string repositoryId, PullRequestLocatorDto identity, CancellationToken token)
    {
        token.ThrowIfCancellationRequested();
        var scope = Resolve(workspaceId, repositoryId, token);
        if (!(await store.ListAsync(workspaceId, token)).Contains(new(repositoryId, identity)))
            throw new PullRequestAccessException("Choose Review on the repository page before opening this pull request.");
        var origin = await origins.GetOriginAsync(scope.CheckoutPath, token);
        var (pull, evidence) = await pullRequests.GetDetailsAsync(origin, identity, token);
        Admit(identity, pull);
        return new(repositoryId, scope.RepositoryName, new(Summary(pull, evidence.Description), evidence.CreatedBy, evidence.SourceBranch,
            evidence.TargetBranch, evidence.Description, evidence.MergeStatus, evidence.Commits, evidence.Changes,
            evidence.Reviewers, evidence.Policies, evidence.ActiveThreads, evidence.ResolvedThreads, evidence.CommentCount, evidence.RequiredApprovals));
    }

    private RepositoryCheckout Resolve(Guid workspaceId, string repositoryId, CancellationToken token) =>
        catalog.ListRepositories(workspaceId, InstallationDefaults.OrganizationId, token)
            .SingleOrDefault(row => row.RepositoryId.ToString("D") == repositoryId)
        ?? throw new PullRequestAccessException("The repository is not registered in this workspace.");

    private static PullRequest Admit(PullRequestLocatorDto identity, PullRequestSnapshotDto value)
    {
        if (value.Identity != identity) throw new PullRequestAccessException("The provider returned a different pull request.");
        return PullRequestMapping.ToDomain(value);
    }

    private static PullRequestSummary Summary(PullRequestSnapshotDto pull, string? description) =>
        new(pull.Identity, pull.Number, pull.ExternalReference, pull.Title, pull.CreatedBy, description,
            pull.Status, pull.IsDraft, pull.WebUrl?.AbsoluteUri, pull.ObservedAtUtc, true);
}

/// <summary>
/// Keeps review membership and observed domain state in one committed operation.
/// </summary>
internal interface IRepositoryReviewStore
{
    /// <summary>Reads membership independently of provider availability.</summary>
    Task<PullRequestReviewReference[]> ListAsync(Guid workspaceId, CancellationToken token);
    /// <summary>Admits one request and its review membership atomically.</summary>
    Task RetainAsync(Guid workspaceId, string repositoryId, PullRequest pull, CancellationToken token);
}

/// <summary>
/// Preserves repository scope in the response without exposing aggregates.
/// </summary>
internal sealed record RepositoryPullRequestDetail(string RepositoryId, string RepositoryName, PullRequestReviewDetails Details);

/// <summary>
/// Presents provider evidence after local review access has been checked.
/// </summary>
internal sealed record PullRequestReviewDetails(PullRequestSummary Summary, string CreatedBy, string SourceBranch,
    string TargetBranch, string? Description, string MergeStatus, PullRequestCommitDto[] Commits, PullRequestChangeDto[] Changes,
    PullRequestReviewerDto[] Reviewers, PullRequestPolicyDto[] Policies, int ActiveThreads, int ResolvedThreads, int CommentCount, int? RequiredApprovals);
