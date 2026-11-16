using Epic.Reviews.Contracts;
using Epic.Reviews.Contracts.PullRequests;
using Epic.Reviews.Domain.PullRequests;
using Epic.Workspace.Contracts;
using Microsoft.EntityFrameworkCore;

namespace Epic.Reviews.Data.Sql;

/// <summary>
/// Retains pull requests for review in SQLite and checks catalog membership again in the transaction that admits one.
/// </summary>
/// <param name="unitOfWork">Runs each operation with its own context and the shared failure policy.</param>
/// <param name="catalog">Resolves the repositories of a workspace and their hosted registrations.</param>
public sealed class SqlitePullRequestReviewStorageService(ReviewsUnitOfWork unitOfWork, IWorkspaceCatalogQueryService catalog) : IPullRequestReviewStorageService
{
    private const string UncertainRetention = "The review outcome is uncertain. Choose Review again to reconcile it.";

    /// <inheritdoc/>
    public Task<PullRequestReviewReference[]> ListAsync(Guid workspaceId, CancellationToken cancellationToken) => unitOfWork.ReadAsync(async session =>
    {
        string[] repositories = Repositories(workspaceId, cancellationToken);
        var rows = await Retained(session, repositories)
            .Select(pullRequest => new
            {
                pullRequest.RepositoryId,
                pullRequest.Provider,
                pullRequest.ProviderOrganization,
                pullRequest.NativeRepositoryId,
                pullRequest.ProviderPrKey
            })
            .ToListAsync(cancellationToken);
        return rows.Select(row => new PullRequestReviewReference(Guid.Parse(row.RepositoryId),
            new PullRequestLocatorDto(new ProviderRepositoryDto(row.Provider, row.ProviderOrganization, row.NativeRepositoryId), row.ProviderPrKey))).ToArray();
    }, cancellationToken);

    /// <inheritdoc/>
    public Task<bool> IsRetainedAsync(Guid workspaceId, Guid repositoryId, PullRequestLocatorDto identity, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(identity);
        return unitOfWork.ReadAsync(session =>
        {
            string repository = repositoryId.ToString("D");
            string[] repositories = Repositories(workspaceId, cancellationToken);
            ProviderRepositoryDto target = identity.Repository;
            string reference = identity.Reference;
            return Retained(session, repositories).AnyAsync(pullRequest =>
                pullRequest.RepositoryId == repository
                && pullRequest.ProviderPrKey == reference
                && pullRequest.Provider == target.Provider
                && pullRequest.ProviderOrganization == target.Organization
                && pullRequest.NativeRepositoryId == target.NativeRepositoryId, cancellationToken);
        }, cancellationToken);
    }

    /// <inheritdoc/>
    public Task RetainAsync(Guid workspaceId, Guid repositoryId, PullRequest pullRequest, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(pullRequest);
        return unitOfWork.WriteAsync(async session =>
        {
            string repository = repositoryId.ToString("D");
            if (!Repositories(workspaceId, cancellationToken).Contains(repository))
            {
                throw new PullRequestAccessException("The repository is no longer registered in this workspace.");
            }

            RepositoryRegistration? registration = catalog.FindRepository(repositoryId, cancellationToken);
            if (registration is null || !RepositoryAdmission.Admits(registration, pullRequest))
            {
                throw new PullRequestAccessException("The pull request target does not match this repository.");
            }

            PullRequestRow observed = await session.PullRequests.StageAsync(repository, pullRequest, cancellationToken);
            bool reviewed = await session.Db.Set<WorkspacePullRequestReviewRow>()
                .AnyAsync(review => review.PullRequestId == observed.PullRequestId, cancellationToken);
            if (!reviewed)
            {
                session.Db.Add(new WorkspacePullRequestReviewRow { PullRequestId = observed.PullRequestId });
            }

            return true;
        }, UncertainRetention, cancellationToken);
    }

    private string[] Repositories(Guid workspaceId, CancellationToken cancellationToken) =>
        catalog.ListRepositories(workspaceId, WorkspaceCatalogScope.OrganizationId, cancellationToken)
            .Select(checkout => checkout.RepositoryId.ToString("D")).ToArray();

    private static IQueryable<PullRequestRow> Retained(ReviewsSession session, string[] repositories) =>
        from review in session.Db.Set<WorkspacePullRequestReviewRow>()
        join pullRequest in session.Db.Set<PullRequestRow>() on review.PullRequestId equals pullRequest.PullRequestId
        where repositories.Contains(pullRequest.RepositoryId)
        select pullRequest;
}
