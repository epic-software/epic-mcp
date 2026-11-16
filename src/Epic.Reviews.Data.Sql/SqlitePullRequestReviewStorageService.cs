using Epic.Reviews.Contracts;
using Epic.Reviews.Contracts.PullRequests;
using Epic.Reviews.Data.Sql.Rows;
using Epic.Reviews.Data.Sql.StoredFormats;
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
    public Task<PullRequestReviewReference[]> ListAsync(Guid workspaceId, CancellationToken cancellationToken) => unitOfWork.ReadAsync(
        async session =>
        {
            var rows = await session.PullRequests.RetainedForReview(Repositories(workspaceId, cancellationToken))
                .Select(pullRequest => new
                {
                    pullRequest.RepositoryId,
                    pullRequest.Provider,
                    pullRequest.ProviderOrganization,
                    pullRequest.NativeRepositoryId,
                    pullRequest.ProviderPrKey
                })
                .ToListAsync(cancellationToken)
                .ConfigureAwait(false);
            return rows
                .Select(row => new PullRequestReviewReference(
                    StoredRepositoryId.Read(row.RepositoryId),
                    new PullRequestLocatorDto(
                        new ProviderRepositoryDto(row.Provider, row.ProviderOrganization, row.NativeRepositoryId),
                        row.ProviderPrKey)))
                .ToArray();
        },
        cancellationToken);

    /// <inheritdoc/>
    public Task<bool> IsRetainedAsync(Guid workspaceId, Guid repositoryId, PullRequestLocatorDto identity, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(identity);
        return unitOfWork.ReadAsync(
            session =>
            {
                string repository = StoredRepositoryId.Write(repositoryId);
                ProviderRepositoryDto target = identity.Repository;
                string reference = identity.Reference;
                return session.PullRequests.RetainedForReview(Repositories(workspaceId, cancellationToken)).AnyAsync(
                    pullRequest => pullRequest.RepositoryId == repository
                        && pullRequest.ProviderPrKey == reference
                        && pullRequest.Provider == target.Provider
                        && pullRequest.ProviderOrganization == target.Organization
                        && pullRequest.NativeRepositoryId == target.NativeRepositoryId,
                    cancellationToken);
            },
            cancellationToken);
    }

    /// <inheritdoc/>
    public Task RetainAsync(Guid workspaceId, Guid repositoryId, PullRequest pullRequest, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(pullRequest);
        return unitOfWork.WriteAsync(
            async session =>
            {
                string repository = StoredRepositoryId.Write(repositoryId);
                if (!Repositories(workspaceId, cancellationToken).Contains(repository))
                {
                    throw new PullRequestAccessException("The repository is no longer registered in this workspace.");
                }

                RepositoryRegistration? registration = catalog.FindRepository(repositoryId, cancellationToken);
                if (registration is null || !RepositoryAdmission.Admits(registration, pullRequest))
                {
                    throw new PullRequestAccessException("The pull request target does not match this repository.");
                }

                PullRequestRow observed = await session.PullRequests.StageAsync(repository, pullRequest, cancellationToken).ConfigureAwait(false);
                await session.PullRequests.RetainForReviewAsync(observed, cancellationToken).ConfigureAwait(false);
                return true;
            },
            UncertainRetention,
            cancellationToken);
    }

    private string[] Repositories(Guid workspaceId, CancellationToken cancellationToken) =>
        catalog.StoredRepositoryIds(workspaceId, WorkspaceCatalogScope.OrganizationId, cancellationToken);
}
