using Epic.Labs.Reviews.Contracts;
using Epic.Infra.Sql;
using Epic.Labs.Reviews.Domain;
using Epic.Labs.Reviews.Domain.Flag;
using Epic.Mcp;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;

namespace Epic.Labs.Reviews.Persistence;

/// <summary>
/// Commits the domain decision and its resulting Finding in one unit of work.
/// </summary>
internal sealed class WorkspaceFlagReview(IDbContextFactory<EpicDbContext> factory) : IWorkspaceFlagReview
{
    /// <inheritdoc/>
    public async ValueTask<string?> DecideAsync(Guid workspaceId, string id, bool accept, string actor, DateTimeOffset now, CancellationToken cancellationToken)
    {
        await using var db = await factory.CreateDbContextAsync(cancellationToken);
        await db.Database.OpenConnectionAsync(cancellationToken);
        using var transaction = ((SqliteConnection)db.Database.GetDbConnection()).BeginTransaction(deferred: false);
        using var enlistment = db.Database.UseTransaction(transaction);
        var identity = new FlagId(id);
        var repositories = SqlWorkspaceCatalog.InContext(db).ListRepositories(workspaceId, cancellationToken: cancellationToken)
            .Select(row => row.RepositoryId.ToString("D")).ToArray();
        var flag = await db.Set<Flag>().Include(x => x.Decision).Include(x => x.DraftContentRevision)
            .SingleOrDefaultAsync(x => x.Id == identity && repositories.Contains(EF.Property<string>(x, "RepositoryId")), cancellationToken)
            ?? throw new ArgumentException("Flag does not exist in the selected workspace.", nameof(id));
        if (flag.Decision is { } previous)
            return (previous.FindingId is not null) == accept ? previous.FindingId?.Value : throw new InvalidOperationException("This Flag already has a different decision.");
        var entry = db.Entry(flag);
        var repositoryId = entry.Property<string>("RepositoryId").CurrentValue!;
        var revisionId = entry.Property<string>("RevisionId").CurrentValue!;
        var pullRequestId = entry.Property<string?>("PullRequestId").CurrentValue;
        var operation = new OperationKey("workspace-flag:" + id);
        Flag updated;
        Epic.Labs.Reviews.Domain.Finding? finding = null;
        if (accept)
        {
            var acceptance = flag.Accept(new(Guid.NewGuid().ToString("N")), operation, actor, now);
            updated = acceptance.Flag;
            finding = await FindingSqlRepository.AddFindingAsync(db, acceptance.InitialFinding, cancellationToken, repositoryId);
            db.Entry(finding).Property("PullRequestId").CurrentValue = pullRequestId;
        }
        else updated = flag.Dismiss(operation, actor, now);
        entry.CurrentValues.SetValues(updated);
        var decision = db.Entry(updated.Decision!);
        decision.Property("FlagId").CurrentValue = flag.Id;
        decision.Property("RepositoryId").CurrentValue = repositoryId;
        decision.Property("ReviewedRevisionId").CurrentValue = revisionId;
        decision.State = EntityState.Added;
        entry.Reference(x => x.Decision).CurrentValue = updated.Decision;
        await db.SaveChangesAsync(cancellationToken);
        cancellationToken.ThrowIfCancellationRequested();
        transaction.Commit();
        return finding?.Id.Value;
    }
}
