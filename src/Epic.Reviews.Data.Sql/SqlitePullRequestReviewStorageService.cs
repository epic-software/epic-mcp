using Epic.Reviews;
using Epic.Reviews.Contracts;
using Epic.Reviews.Contracts.PullRequests;
using Epic.Reviews.Domain.PullRequests;
using Epic.Workspace.Contracts;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Storage;

namespace Epic.Reviews.Data.Sql;

/// <summary>
/// Rechecks catalog membership in the transaction that admits a review.
/// </summary>
internal sealed class SqlitePullRequestReviewStorageService(string databasePath, IWorkspaceCatalogQueryService catalog) : IPullRequestReviewStorageService
{
    /// <inheritdoc/>
    public async Task<PullRequestReviewReference[]> ListAsync(Guid workspaceId, CancellationToken token)
    {
        await using ReviewsDbContext db = ReviewsDbContextFactory.Create(databasePath);
        await db.Database.OpenConnectionAsync(token);
        using SqliteTransaction transaction = ((Microsoft.Data.Sqlite.SqliteConnection)db.Database.GetDbConnection()).BeginTransaction(deferred: true);
        using IDbContextTransaction? enlistment = db.Database.UseTransaction(transaction);
        var ids = catalog.ListRepositories(workspaceId, WorkspaceCatalogScope.OrganizationId, token).Select(row => row.RepositoryId.ToString("D")).ToArray();
        var rows = await (from review in db.Set<WorkspacePullRequestReviewRow>()
                          join pull in db.Set<PullRequest>() on review.PullRequestId equals EF.Property<string>(pull, PullRequestConfiguration.PullRequestId)
                          let repositoryId = EF.Property<string>(pull, PullRequestConfiguration.RepositoryId)
                          where ids.Contains(repositoryId)
                          select new { RepositoryId = repositoryId, pull.TargetRepository, Reference = EF.Property<string>(pull, PullRequestConfiguration.ProviderPrKey) })
            .ToListAsync(token);
        await transaction.CommitAsync(token);
        return rows.Select(row => new PullRequestReviewReference(Guid.Parse(row.RepositoryId),
            new(new(row.TargetRepository.Provider, row.TargetRepository.Organization, row.TargetRepository.NativeRepositoryId), row.Reference))).ToArray();
    }

    /// <inheritdoc/>
    public async Task RetainAsync(Guid workspaceId, Guid repositoryId, PullRequest pull, CancellationToken token)
    {
        await using ReviewsDbContext db = ReviewsDbContextFactory.Create(databasePath);
        await db.Database.OpenConnectionAsync(token);
        using SqliteTransaction transaction = ((Microsoft.Data.Sqlite.SqliteConnection)db.Database.GetDbConnection()).BeginTransaction(deferred: false);
        using IDbContextTransaction? enlistment = db.Database.UseTransaction(transaction);
        if (!catalog.ListRepositories(workspaceId, WorkspaceCatalogScope.OrganizationId, token).Any(row => row.RepositoryId == repositoryId))
        {
            throw new PullRequestAccessException("The repository is no longer registered in this workspace.");
        }

        RepositoryRegistration? registration = catalog.FindRepository(repositoryId, token);
        // Local setup retains no hosted inventory; the application verifies the checkout origin with its provider.
        if (registration is null || registration.HostedRepositories.Count != 0 && !RepositoryTargetIdentity.Matches(registration, pull))
        {
            throw new PullRequestAccessException("The pull request target does not match this repository.");
        }

        PullRequest observation = await PullRequestObservationWriter.StageAsync(db, repositoryId.ToString("D"), pull, token);
        var pullRequestId = db.Entry(observation).Property<string>(PullRequestConfiguration.PullRequestId).CurrentValue!;
        if (!await db.Set<WorkspacePullRequestReviewRow>().AnyAsync(review => review.PullRequestId == pullRequestId, token))
        {
            db.Add(new WorkspacePullRequestReviewRow(pullRequestId));
        }

        await db.SaveChangesAsync(token);
        await transaction.CommitAsync(token);
    }
}
