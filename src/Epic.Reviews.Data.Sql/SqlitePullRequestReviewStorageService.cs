using Epic.Reviews;
using Epic.Workspace.Catalog.Data.Sql;
using Epic.Workspace.Contracts;
using Epic.Reviews.Contracts.PullRequests;
using Epic.Reviews.Contracts;
using Epic.Reviews.Domain.PullRequests;
using Microsoft.EntityFrameworkCore;

namespace Epic.Reviews.Data.Sql;

/// <summary>
/// Rechecks catalog membership in the transaction that admits a review.
/// </summary>
internal sealed class SqlitePullRequestReviewStorageService(string databasePath) : IPullRequestReviewStorageService
{
    /// <inheritdoc/>
    public async Task<PullRequestReviewReference[]> ListAsync(Guid workspaceId, CancellationToken token)
    {
        await using var db = ReviewsDbContextFactory.Create(databasePath);
        await db.Database.OpenConnectionAsync(token);
        using var transaction = ((Microsoft.Data.Sqlite.SqliteConnection)db.Database.GetDbConnection()).BeginTransaction(deferred: true);
        using var enlistment = db.Database.UseTransaction(transaction);
        var ids = SqliteWorkspaceCatalogQueryService.InContext(db).ListRepositories(workspaceId, WorkspaceCatalogScope.OrganizationId, token).Select(row => row.RepositoryId.ToString("D")).ToArray();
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
        await using var db = ReviewsDbContextFactory.Create(databasePath);
        await db.Database.OpenConnectionAsync(token);
        using var transaction = ((Microsoft.Data.Sqlite.SqliteConnection)db.Database.GetDbConnection()).BeginTransaction(deferred: false);
        using var enlistment = db.Database.UseTransaction(transaction);
        if (!SqliteWorkspaceCatalogQueryService.InContext(db).ListRepositories(workspaceId, WorkspaceCatalogScope.OrganizationId, token).Any(row => row.RepositoryId == repositoryId))
            throw new PullRequestAccessException("The repository is no longer registered in this workspace.");
        var observation = await PullRequestObservationWriter.StageAsync(db, repositoryId.ToString("D"), pull, token);
        var pullRequestId = db.Entry(observation).Property<string>(PullRequestConfiguration.PullRequestId).CurrentValue!;
        if (!await db.Set<WorkspacePullRequestReviewRow>().AnyAsync(review => review.PullRequestId == pullRequestId, token))
            db.Add(new WorkspacePullRequestReviewRow(pullRequestId));
        await db.SaveChangesAsync(token);
        await transaction.CommitAsync(token);
    }
}
