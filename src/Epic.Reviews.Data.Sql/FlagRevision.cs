using Epic.Reviews.Contracts;
using Epic.Reviews.Domain.Base;
using Epic.Reviews.Domain.Flag;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Storage;

namespace Epic.Reviews.Data.Sql;

internal sealed partial class SqliteFindingStorageService
{
    /// <inheritdoc/>
    public ValueTask<RegisteredFlag> ReviseAsync(ReviseFlag request, CancellationToken cancellationToken) => ExecuteAsync(async db =>
    {
        ArgumentNullException.ThrowIfNull(request);
        await db.Database.OpenConnectionAsync(cancellationToken);
        using SqliteTransaction transaction = ((SqliteConnection)db.Database.GetDbConnection()).BeginTransaction(deferred: false);
        using IDbContextTransaction? enlistment = db.Database.UseTransaction(transaction);
        string[] repositories = catalog.ListRepositories(request.WorkspaceId, cancellationToken: cancellationToken)
            .Select(row => row.RepositoryId.ToString("D")).ToArray();
        var identity = new FlagId(request.FlagId);
        Flag flag = await db.Set<Flag>().Include(item => item.DraftContentRevision).Include(item => item.Decision)
            .SingleOrDefaultAsync(item => item.Id == identity && repositories.Contains(EF.Property<string>(item, "RepositoryId")), cancellationToken)
            ?? throw new FlagNotFoundException(request.FlagId);
        ConcernContentRevision revision = request.ToRevision(flag.Repository.Value);
        Flag updated = flag.Revise(revision);
        FlagDisplayNumber display = await db.Set<FlagDisplayNumber>().SingleAsync(item => item.FlagId == identity, cancellationToken);
        if (ReferenceEquals(flag, updated))
        {
            return Receipt(flag, display);
        }

        string repositoryId = db.Entry(flag).Property<string>("RepositoryId").CurrentValue!;
        await AdmitRevisionAsync(db, repositoryId, revision, cancellationToken);
        await db.SaveChangesAsync(cancellationToken);
        string previousId = flag.DraftContentRevisionId.RevisionId.Value;
        string nextId = revision.Reference.RevisionId.Value;
        // RevisionId belongs to an EF alternate key. A guarded owner-table update avoids mutating a tracked key.
        int changed = await db.Database.ExecuteSqlAsync($"""
            UPDATE Flags SET RevisionId = {nextId}
            WHERE FlagId = {request.FlagId} AND RepositoryId = {repositoryId} AND RevisionId = {previousId} AND State = 'Raised'
            """, cancellationToken);
        if (changed != 1)
        {
            throw new FindingStorageException(FindingStorageFailure.Conflict, "Flag evidence no longer matches the selected revision.",
                new InvalidOperationException("The guarded Flag revision update did not change one row."));
        }

        cancellationToken.ThrowIfCancellationRequested();
        try { transaction.Commit(); }
        catch (Exception error) when (error is SqliteException or IOException)
        {
            throw new FindingStorageException(FindingStorageFailure.OutcomeUnknown,
                "Flag revision outcome is uncertain. Retry the same Flag and revision identity.", error);
        }
        return Receipt(updated, display);
    }, cancellationToken);
}
