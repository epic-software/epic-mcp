using Epic.Reviews.Contracts;
using Epic.Reviews.Contracts.Git;
using Epic.Reviews.Contracts.PullRequests;
using Epic.Reviews.Domain.PullRequests;
using Epic.Workspace.Contracts;

namespace Epic.Reviews;

/// <summary>
/// Owns admission and access rules for durable pull request reviews.
/// </summary>
public sealed class PullRequestReviews(IWorkspaceCatalogQueryService catalog, IPullRequestReviewStorageService store,
    IGitOriginQueryService origins, IPullRequestQueryService pullRequests)
{
    /// <summary>
    /// Lets callers join membership without obtaining retained domain state.
    /// </summary>
    /// <param name="workspaceId">The workspace whose retained review memberships are requested.</param>
    /// <param name="token">Cancels the storage read.</param>
    /// <returns>Repository-qualified identities; this read does not contact the provider.</returns>
    public Task<PullRequestReviewReference[]> ListAsync(Guid workspaceId, CancellationToken token) =>
        store.ListAsync(workspaceId, token);

    /// <summary>
    /// Rechecks provider identity before committing explicit review intent.
    /// </summary>
    /// <param name="workspaceId">The selected workspace used to admit repository membership.</param>
    /// <param name="repositoryId">The registered repository being reviewed.</param>
    /// <param name="identity">The exact provider repository and pull-request reference to revalidate.</param>
    /// <param name="token">Cancels admission, provider reads and retention.</param>
    /// <returns>A provider summary marked local after membership commits.</returns>
    /// <exception cref="PullRequestAccessException">Membership, provider access or returned identity fails admission.</exception>
    public async Task<PullRequestSummary> ReviewAsync(Guid workspaceId, Guid repositoryId, PullRequestLocatorDto identity, CancellationToken token)
    {
        token.ThrowIfCancellationRequested();
        RepositoryCheckout scope = Resolve(workspaceId, repositoryId, token);
        var origin = await origins.GetOriginAsync(scope.CheckoutPath, token);
        PullRequestPreviewDto preview = await pullRequests.GetAsync(origin, identity, token);
        PullRequest pull = Admit(identity, preview.Observation);
        await store.RetainAsync(workspaceId, repositoryId, pull, token);
        return Summary(preview.Observation, preview.Description);
    }

    /// <summary>
    /// Requires a retained review before retrieving provider evidence.
    /// </summary>
    /// <param name="workspaceId">The workspace owning the retained review membership.</param>
    /// <param name="repositoryId">The registered repository selected by the caller.</param>
    /// <param name="identity">The previously retained provider identity.</param>
    /// <param name="token">Cancels catalog, storage and provider reads.</param>
    /// <returns>The selected checkout and its current provider evidence.</returns>
    /// <exception cref="PullRequestAccessException">The review is not retained or provider identity/access fails admission.</exception>
    public async Task<RepositoryPullRequestDetail> DetailAsync(Guid workspaceId, Guid repositoryId, PullRequestLocatorDto identity, CancellationToken token)
    {
        token.ThrowIfCancellationRequested();
        RepositoryCheckout scope = Resolve(workspaceId, repositoryId, token);
        if (!(await store.ListAsync(workspaceId, token)).Contains(new(repositoryId, identity)))
        {
            throw new PullRequestAccessException("Choose Review on the repository page before opening this pull request.");
        }

        var origin = await origins.GetOriginAsync(scope.CheckoutPath, token);
        (PullRequestSnapshotDto? pull, PullRequestEvidenceDto? evidence) = await pullRequests.GetDetailsAsync(origin, identity, token);
        Admit(identity, pull);
        return new(repositoryId, scope.RepositoryName, new(Summary(pull, evidence.Description), evidence.CreatedBy, evidence.SourceBranch,
            evidence.TargetBranch, evidence.Description, evidence.MergeStatus, evidence.Commits, evidence.Changes,
            evidence.Reviewers, evidence.Policies, evidence.ActiveThreads, evidence.ResolvedThreads, evidence.CommentCount, evidence.RequiredApprovals));
    }

    private RepositoryCheckout Resolve(Guid workspaceId, Guid repositoryId, CancellationToken token) =>
        catalog.ListRepositories(workspaceId, WorkspaceCatalogScope.OrganizationId, token)
            .SingleOrDefault(row => row.RepositoryId == repositoryId)
        ?? throw new PullRequestAccessException("The repository is not registered in this workspace.");

    private static PullRequest Admit(PullRequestLocatorDto identity, PullRequestSnapshotDto value)
    {
        if (value.Identity != identity)
        {
            throw new PullRequestAccessException("The provider returned a different pull request.");
        }

        return PullRequestMapping.ToDomain(value);
    }

    private static PullRequestSummary Summary(PullRequestSnapshotDto pull, string? description) =>
        new(pull.Identity, pull.Number, pull.ExternalReference, pull.Title, pull.CreatedBy, description,
            pull.Status, pull.IsDraft, pull.WebUrl?.AbsoluteUri, pull.ObservedAtUtc, true);
}

/// <summary>
/// Keeps review membership and observed domain state in one committed operation.
/// </summary>
public interface IPullRequestReviewStorageService
{
    /// <summary>
    /// Reads membership independently of provider availability.
    /// </summary>
    /// <param name="workspaceId">The workspace admitting the repository-qualified identities.</param>
    /// <param name="token">Cancels the snapshot read.</param>
    /// <returns>The retained review identities in this scope.</returns>
    Task<PullRequestReviewReference[]> ListAsync(Guid workspaceId, CancellationToken token);
    /// <summary>
    /// Admits one request and its review membership atomically.
    /// </summary>
    /// <param name="workspaceId">The workspace used to recheck repository membership inside the transaction.</param>
    /// <param name="repositoryId">The registered repository whose hosted target must match the observation.</param>
    /// <param name="pull">Validated provider facts. Retention records explicit local review intent.</param>
    /// <param name="token">Cancels before commit; cancellation cannot undo a committed observation.</param>
    /// <returns>Completion after the observation and membership commit together.</returns>
    Task RetainAsync(Guid workspaceId, Guid repositoryId, PullRequest pull, CancellationToken token);
}
