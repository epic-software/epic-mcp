using Epic.Reviews.Contracts;
using Epic.Reviews.Contracts.PullRequests;
using Epic.Reviews.Data.Sql.Projections;
using Epic.Reviews.Data.Sql.Rows;
using Epic.Reviews.Data.Sql.StoredFormats;
using Epic.Reviews.Domain.PullRequests;
using Epic.Workspace.Contracts;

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
        async db =>
        {
            List<RetainedPullRequestRow> rows = await db.PullRequestStore
                .ListRetainedForReviewAsync(Repositories(workspaceId, cancellationToken), cancellationToken)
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
            db => db.PullRequestStore.IsRetainedForReviewAsync(
                Repositories(workspaceId, cancellationToken),
                StoredRepositoryId.Write(repositoryId),
                identity,
                cancellationToken),
            cancellationToken);
    }

    /// <inheritdoc/>
    public async Task SelectForReviewAsync(Guid workspaceId, Guid repositoryId, PullRequest pullRequest, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(pullRequest);
        await using ReviewsDbContext db = await unitOfWork.BeginWriteAsync(cancellationToken).ConfigureAwait(false);
        try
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

            PullRequestRow observed = await db.PullRequestStore.StageAsync(repository, pullRequest, cancellationToken).ConfigureAwait(false);
            await db.PullRequestStore.SelectForReviewAsync(observed, cancellationToken).ConfigureAwait(false);
            await ReviewsUnitOfWork.SaveAndCommitAsync(db, UncertainRetention, cancellationToken).ConfigureAwait(false);
        }
        catch (Exception error) when (ReviewStorageFailures.Translate(error) is { } translated)
        {
            throw translated;
        }
    }

    private string[] Repositories(Guid workspaceId, CancellationToken cancellationToken) =>
        catalog.ListStoredRepositoryIds(workspaceId, WorkspaceCatalogScope.OrganizationId, cancellationToken);
}
