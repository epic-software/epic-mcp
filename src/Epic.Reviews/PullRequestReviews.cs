using Epic.Reviews.Contracts;
using Epic.Reviews.Contracts.Git;
using Epic.Reviews.Contracts.PullRequests;
using Epic.Reviews.Domain;
using Epic.Reviews.Domain.PullRequests;
using Epic.Workspace.Contracts;

namespace Epic.Reviews;

/// <summary>
/// Retains pull requests for review and reads the evidence of retained ones.
/// </summary>
public interface IPullRequestReviewService
{
    /// <summary>
    /// Lists the pull requests retained for review in a workspace, without contacting a provider.
    /// </summary>
    /// <param name="workspaceId">The workspace whose retained reviews are requested.</param>
    /// <param name="cancellationToken">Cancels the storage read.</param>
    /// <returns>The retained identities, qualified by repository.</returns>
    /// <exception cref="ReviewStorageException">The store is unavailable.</exception>
    Task<PullRequestReviewReference[]> ListAsync(Guid workspaceId, CancellationToken cancellationToken);

    /// <summary>
    /// Reads the pull request from its provider again and retains it for review.
    /// </summary>
    /// <param name="workspaceId">The selected workspace used to admit repository membership.</param>
    /// <param name="repositoryId">The registered repository being reviewed.</param>
    /// <param name="identity">The exact provider repository and pull request reference.</param>
    /// <param name="cancellationToken">Cancels admission, provider reads and retention.</param>
    /// <returns>The provider summary, marked local.</returns>
    /// <exception cref="PullRequestAccessException">
    /// Membership or provider access fails, or the provider answers with another or an invalid pull request.
    /// </exception>
    /// <exception cref="ReviewStorageException">The store is unavailable, or the commit outcome is unknown.</exception>
    Task<PullRequestSummary> ReviewAsync(Guid workspaceId, Guid repositoryId, PullRequestLocatorDto identity, CancellationToken cancellationToken);

    /// <summary>
    /// Reads the current provider evidence of a pull request that is retained for review.
    /// </summary>
    /// <param name="workspaceId">The workspace owning the retained review.</param>
    /// <param name="repositoryId">The registered repository selected by the caller.</param>
    /// <param name="identity">The retained provider identity.</param>
    /// <param name="cancellationToken">Cancels catalog, storage and provider reads.</param>
    /// <returns>The repository and the current provider evidence.</returns>
    /// <exception cref="PullRequestAccessException">
    /// The review is not retained, membership or provider access fails, or the provider answers with another
    /// or an invalid pull request.
    /// </exception>
    /// <exception cref="ReviewStorageException">The store is unavailable.</exception>
    Task<RepositoryPullRequestDetail> DetailAsync(Guid workspaceId, Guid repositoryId, PullRequestLocatorDto identity, CancellationToken cancellationToken);
}

/// <summary>
/// Owns admission and access rules for durable pull request reviews.
/// </summary>
/// <param name="catalog">Resolves the repositories of a workspace.</param>
/// <param name="store">Retains review membership with the observed pull request.</param>
/// <param name="origins">Reads the Git origin of a checkout.</param>
/// <param name="pullRequests">Reads pull requests from the provider of that origin.</param>
/// <param name="heads">Reports whether the current origin has a configured head reader.</param>
public sealed class PullRequestReviews(IWorkspaceRepositoryAssignments catalog, IPullRequestReviewStorageService store,
    IGitOriginQueryService origins, IPullRequestQueryService pullRequests, IPullRequestHeadReader? heads = null) : IPullRequestReviewService
{
    /// <inheritdoc />
    public Task<PullRequestReviewReference[]> ListAsync(Guid workspaceId, CancellationToken cancellationToken) =>
        store.ListAsync(workspaceId, cancellationToken);

    /// <inheritdoc />
    public async Task<PullRequestSummary> ReviewAsync(Guid workspaceId, Guid repositoryId, PullRequestLocatorDto identity, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        RepositoryCheckout checkout = Resolve(workspaceId, repositoryId, cancellationToken);
        string origin = await origins.GetOriginAsync(checkout.CheckoutPath, cancellationToken);
        PullRequestPreviewDto preview = await pullRequests.GetAsync(origin, identity, cancellationToken);
        PullRequest pullRequest = Admit(identity, preview.Observation);
        await store.SelectForReviewAsync(workspaceId, repositoryId, pullRequest, cancellationToken);
        return PullRequestMapping.ToSummary(preview.Observation, preview.Description, isLocal: true);
    }

    /// <inheritdoc />
    public async Task<RepositoryPullRequestDetail> DetailAsync(Guid workspaceId, Guid repositoryId, PullRequestLocatorDto identity, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        RepositoryCheckout checkout = Resolve(workspaceId, repositoryId, cancellationToken);
        if (!await store.IsRetainedAsync(workspaceId, repositoryId, identity, cancellationToken))
        {
            throw new PullRequestAccessException("Choose Start review on the Pull requests page before opening this pull request.");
        }

        string origin = await origins.GetOriginAsync(checkout.CheckoutPath, cancellationToken);
        (PullRequestSnapshotDto observation, PullRequestEvidenceDto evidence) = await pullRequests.GetDetailsAsync(origin, identity, cancellationToken);
        Admit(identity, observation);
        var details = new PullRequestReviewDetails(
            Summary: PullRequestMapping.ToSummary(observation, evidence.Description, isLocal: true),
            CreatedBy: evidence.CreatedBy,
            SourceBranch: evidence.SourceBranch,
            TargetBranch: evidence.TargetBranch,
            Description: evidence.Description,
            MergeStatus: evidence.MergeStatus,
            Commits: evidence.Commits,
            Changes: evidence.Changes,
            Reviewers: evidence.Reviewers,
            Policies: evidence.Policies,
            ActiveThreads: evidence.ActiveThreads,
            ResolvedThreads: evidence.ResolvedThreads,
            CommentCount: evidence.CommentCount,
            RequiredApprovals: evidence.RequiredApprovals);
        return new RepositoryPullRequestDetail(repositoryId, checkout.RepositoryName, details)
        {
            ProviderCanOpenWorktree = heads?.SupportsOrigin(origin) == true
        };
    }

    private RepositoryCheckout Resolve(Guid workspaceId, Guid repositoryId, CancellationToken cancellationToken) =>
        catalog.ListReviewCheckouts(workspaceId, WorkspaceCatalogScope.OrganizationId, cancellationToken)
            .SingleOrDefault(row => row.RepositoryId == repositoryId)
        ?? throw new PullRequestAccessException("The repository is not registered in this workspace.");

    private static PullRequest Admit(PullRequestLocatorDto identity, PullRequestSnapshotDto observation)
    {
        if (observation.Identity != identity)
        {
            throw new PullRequestAccessException("The provider returned a different pull request.");
        }

        try
        {
            return PullRequestMapping.ToDomain(observation);
        }
        catch (Exception error) when (error is ReviewRuleException or ArgumentException)
        {
            // The provider answered, but with facts the model cannot hold. That is its fault, not the caller's.
            throw new PullRequestAccessException("The provider returned an invalid pull request.", PullRequestFailureKind.InvalidResponse, error);
        }
    }
}

/// <summary>
/// Keeps review membership and the observed pull request in one committed operation.
/// </summary>
public interface IPullRequestReviewStorageService
{
    /// <summary>
    /// Lists the retained reviews of a workspace, independently of provider availability.
    /// </summary>
    /// <param name="workspaceId">The workspace whose registered repositories define the scope.</param>
    /// <param name="cancellationToken">Cancels the read.</param>
    /// <returns>The retained review identities in this scope.</returns>
    /// <exception cref="ReviewStorageException">The store is unavailable.</exception>
    Task<PullRequestReviewReference[]> ListAsync(Guid workspaceId, CancellationToken cancellationToken);

    /// <summary>
    /// Tells whether one pull request is retained for review in a workspace.
    /// </summary>
    /// <param name="workspaceId">The workspace whose registered repositories define the scope.</param>
    /// <param name="repositoryId">The registered repository.</param>
    /// <param name="identity">The provider repository and pull request reference.</param>
    /// <param name="cancellationToken">Cancels the read.</param>
    /// <returns>True when the review is retained for that repository within the workspace.</returns>
    /// <exception cref="ReviewStorageException">The store is unavailable.</exception>
    Task<bool> IsRetainedAsync(Guid workspaceId, Guid repositoryId, PullRequestLocatorDto identity, CancellationToken cancellationToken);

    /// <summary>
    /// Retains one observed pull request and its review membership atomically.
    /// </summary>
    /// <param name="workspaceId">The workspace used to check repository membership again inside the transaction.</param>
    /// <param name="repositoryId">The registered repository whose hosted target must match the observation.</param>
    /// <param name="pullRequest">Validated provider facts. Retention records explicit local review intent.</param>
    /// <param name="cancellationToken">Cancels before commit; cancellation cannot undo a committed observation.</param>
    /// <returns>Completion after the observation and membership committed together.</returns>
    /// <exception cref="PullRequestAccessException">
    /// The repository is no longer registered in the workspace, or the pull request does not target it.
    /// </exception>
    /// <exception cref="ReviewStorageException">The store is unavailable, or the commit outcome is unknown.</exception>
    Task SelectForReviewAsync(Guid workspaceId, Guid repositoryId, PullRequest pullRequest, CancellationToken cancellationToken);
}
