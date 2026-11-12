using Epic.Configuration;
using Epic.Providers.Contracts.PullRequests;
using Epic.Labs.Reviews.Contracts;
using Epic.Infra.Sql;
using Epic.Infra.Sql.Findings;
using Epic.Labs.Reviews.Domain.PullRequests;
using Microsoft.EntityFrameworkCore;

namespace Epic.Labs.Reviews.Persistence;

/// <summary>
/// Rechecks catalog membership in the transaction that admits a review.
/// </summary>
internal sealed class RepositoryReviewStore(string databasePath) : IRepositoryReviewStore
{
    /// <inheritdoc/>
    public async Task<PullRequestReviewReference[]> ListAsync(Guid workspaceId, CancellationToken token)
    {
        await using var db = EpicDbContextFactory.Create(databasePath);
        var ids = SqlWorkspaceCatalog.InContext(db).ListRepositories(workspaceId, InstallationDefaults.OrganizationId, token).Select(row => row.RepositoryId.ToString("D")).ToArray();
        var rows = await (from review in db.Set<WorkspacePullRequestReviewRow>()
            join pull in db.Set<PullRequest>() on review.PullRequestId equals EF.Property<string>(pull, PullRequestConfiguration.PullRequestId)
            let repositoryId = EF.Property<string>(pull, PullRequestConfiguration.RepositoryId)
            where ids.Contains(repositoryId)
            select new { RepositoryId = repositoryId, pull.TargetRepository, Reference = EF.Property<string>(pull, PullRequestConfiguration.ProviderPrKey) })
            .ToListAsync(token);
        return rows.Select(row => new PullRequestReviewReference(row.RepositoryId,
            new(new(row.TargetRepository.Provider, row.TargetRepository.Organization, row.TargetRepository.NativeRepositoryId), row.Reference))).ToArray();
    }

    /// <inheritdoc/>
    public async Task RetainAsync(Guid workspaceId, string repositoryId, PullRequest pull, CancellationToken token)
    {
        await using var db = EpicDbContextFactory.Create(databasePath);
        await db.Database.OpenConnectionAsync(token);
        using var transaction = ((Microsoft.Data.Sqlite.SqliteConnection)db.Database.GetDbConnection()).BeginTransaction(deferred: false);
        using var enlistment = db.Database.UseTransaction(transaction);
        if (!SqlWorkspaceCatalog.InContext(db).ListRepositories(workspaceId, InstallationDefaults.OrganizationId, token).Any(row => row.RepositoryId.ToString("D") == repositoryId))
            throw new PullRequestAccessException("The repository is no longer registered in this workspace.");
        var observation = await PullRequestObservations.StageAsync(db, repositoryId, pull, token);
        var pullRequestId = db.Entry(observation).Property<string>(PullRequestConfiguration.PullRequestId).CurrentValue!;
        if (!await db.Set<WorkspacePullRequestReviewRow>().AnyAsync(review => review.PullRequestId == pullRequestId, token))
            db.Add(new WorkspacePullRequestReviewRow(pullRequestId));
        await db.SaveChangesAsync(token);
        await transaction.CommitAsync(token);
    }
}
