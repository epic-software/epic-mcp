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
/// <param name="assignments">Supplies the same workspace membership policy as the Reviews use cases.</param>
public sealed class SqlitePullRequestReviewStorageService(ReviewsUnitOfWork unitOfWork, IWorkspaceCatalogQueryService catalog,
    IWorkspaceRepositoryAssignments assignments) : IPullRequestReviewStorageService
{
    private const string UncertainRetention = "The review outcome is uncertain. Choose Review again to reconcile it.";

    /// <inheritdoc/>
    public Task<PullRequestReviewReference[]> ListAsync(Guid workspaceId, CancellationToken cancellationToken) => unitOfWork.ReadAsync(
        db =>
        {
            List<RetainedPullRequestRow> rows = db.PullRequestStore
                .ListRetainedForReview(Repositories(workspaceId, cancellationToken), cancellationToken);
            var pins = new Dictionary<Guid, ProviderRepositoryDto?>();
            return rows.Select(row =>
            {
                Guid repositoryId = row.RepositoryId;
                var identity = new ProviderRepositoryDto(row.Provider, row.ProviderOrganization, row.NativeRepositoryId);
                if (row.Provider == "github")
                {
                    if (!pins.TryGetValue(repositoryId, out ProviderRepositoryDto? pin))
                    {
                        pin = RepositoryAdmission.GitHubPin(catalog.FindRepository(repositoryId, cancellationToken));
                        pins.Add(repositoryId, pin);
                    }

                    if (pin?.NativeRepositoryId == row.NativeRepositoryId)
                    {
                        identity = pin;
                    }
                }

                return new PullRequestReviewReference(repositoryId, new PullRequestLocatorDto(identity, row.ProviderPrKey));
            }).Distinct().ToArray();
        },
        cancellationToken);

    /// <inheritdoc/>
    public Task<bool> IsRetainedAsync(Guid workspaceId, Guid repositoryId, PullRequestLocatorDto identity, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(identity);
        return unitOfWork.ReadAsync(
            db => db.PullRequestStore.IsRetainedForReview(
                Repositories(workspaceId, cancellationToken),
                repositoryId,
                identity,
                identity.Repository.Provider == "github"
                    && RepositoryAdmission.GitHubPin(catalog.FindRepository(repositoryId, cancellationToken)) == identity.Repository,
                cancellationToken),
            cancellationToken);
    }

    /// <inheritdoc/>
    public Task SelectForReviewAsync(Guid workspaceId, Guid repositoryId, PullRequest pullRequest, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(pullRequest);
        return unitOfWork.WriteAsync<bool>(db =>
        {
            Guid repository = repositoryId;
            if (!Repositories(workspaceId, cancellationToken).Contains(repository))
            {
                throw new PullRequestAccessException("The repository is no longer registered in this workspace.");
            }

            RepositoryRegistration? registration = catalog.FindRepository(repositoryId, cancellationToken);
            if (registration is null || !RepositoryAdmission.Admits(registration, pullRequest))
            {
                throw new PullRequestAccessException("The pull request target does not match this repository.");
            }

            PullRequestRow observed = db.PullRequestStore.Stage(repository, pullRequest, cancellationToken,
                RepositoryAdmission.IsGitHubPin(registration, pullRequest.TargetRepository));
            db.PullRequestStore.SelectForReview(observed, cancellationToken);

            return new(true, HasWrite: db.ChangeTracker.HasChanges());
        }, UncertainRetention, cancellationToken);
    }

    private Guid[] Repositories(Guid workspaceId, CancellationToken cancellationToken) =>
        assignments.ListRepositoryIds(workspaceId, WorkspaceCatalogScope.OrganizationId, cancellationToken);
}
