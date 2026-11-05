using Epic.Infra.Sql;
using Epic.Infra.Sql.Findings;
using Epic.Domain.Reviews.Flag;
using Epic.Mcp;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;

namespace Epic.Labs.Findings.Persistence;

/// <summary>
/// Commits the decision and the Finding in the same unit of work.
/// </summary>
internal sealed class WorkspaceFlagReview(IDbContextFactory<EpicDbContext> factory) : IWorkspaceFlagReview
{
    /// <inheritdoc/>
    public async ValueTask<string?> DecideAsync(string id, bool accept, string actor, DateTimeOffset now,
        CancellationToken cancellationToken)
    {
        await using var db = await factory.CreateDbContextAsync(cancellationToken);
        await db.Database.OpenConnectionAsync(cancellationToken);
        using var transaction = ((SqliteConnection)db.Database.GetDbConnection()).BeginTransaction(deferred: false);
        using var enlistment = db.Database.UseTransaction(transaction);
        var row = await db.Set<FlagRow>().Include(x => x.Decision)
            .SingleOrDefaultAsync(x => x.FlagId == id, cancellationToken)
            ?? throw new ArgumentException("Flag does not exist.", nameof(id));
        var outcome = accept ? "Accepted" : "Dismissed";
        if (row.Decision is { } previous)
            return previous.Outcome == outcome
                ? previous.FindingId
                : throw new InvalidOperationException("This Flag already has a different decision.");

        var retained = await db.Set<RevisionRow>().FindAsync([row.RepositoryId, row.RevisionId], cancellationToken)
            ?? throw new InvalidDataException("The Flag revision is missing.");
        var flag = Flag.Raise(new(id), new(row.OwnerReference), FindingSqlRepository.ReadRevision(retained),
            new DateTimeOffset(row.RaisedUtcTicks, TimeSpan.Zero).ToOffset(TimeSpan.FromMinutes(row.RaisedOffsetMinutes)), row.RaisedBy);
        var operation = new Epic.Domain.Reviews.OperationKey("workspace-flag:" + id);
        FindingRow? finding = null;
        if (accept)
        {
            var acceptance = flag.Accept(new(Guid.NewGuid().ToString("N")), operation, actor, now);
            finding = await FindingSqlRepository.AddFindingAsync(db, acceptance.InitialFinding, cancellationToken, row.RepositoryId);
            finding.PullRequestId = row.PullRequestId;
        }
        else
        {
            flag.Dismiss(operation, actor, now);
        }

        db.Add(new FlagDecisionRow
        {
            FlagId = id,
            RepositoryId = row.RepositoryId,
            ReviewedRevisionId = row.RevisionId,
            Outcome = outcome,
            FindingId = finding?.FindingId,
            FindingInitialRevisionId = finding?.InitialRevisionId,
            DecidedBy = actor,
            DecidedUtcTicks = now.UtcTicks,
            DecidedOffsetMinutes = (short)now.Offset.TotalMinutes
        });
        await db.SaveChangesAsync(cancellationToken);
        cancellationToken.ThrowIfCancellationRequested();
        transaction.Commit();
        return finding?.FindingId;
    }
}
