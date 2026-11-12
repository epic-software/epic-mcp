using Epic.Reviews;
using Epic.Workspace.Catalog.Data.Sql;
using Epic.Reviews.Domain.Flag;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;

namespace Epic.Reviews.Data.Sql;

internal sealed partial class SqliteFindingStorageService
{
    /// <inheritdoc/>
    public ValueTask<RegisteredFlag> RegisterAsync(RegisterFlag request, CancellationToken cancellationToken) => ExecuteAsync(async db =>
    {
        ArgumentNullException.ThrowIfNull(request);
        await db.Database.OpenConnectionAsync(cancellationToken);
        using var transaction = ((SqliteConnection)db.Database.GetDbConnection()).BeginTransaction(deferred: false);
        using var enlistment = db.Database.UseTransaction(transaction);
        var repositoryId = request.RepositoryId.ToString("D");
        var checkout = SqliteWorkspaceCatalogQueryService.InContext(db).ListRepositories(request.WorkspaceId, cancellationToken: cancellationToken)
            .SingleOrDefault(row => row.RepositoryId == request.RepositoryId)
            ?? throw new ArgumentException("Choose a repository registered in the selected workspace.");
        var repositoryKey = checkout.ShortName ?? checkout.RepositoryName;

        var flag = request.Raise(repositoryKey, DateTimeOffset.UtcNow);
        var retained = await db.Set<Flag>().Include(item => item.DraftContentRevision)
            .SingleOrDefaultAsync(item => item.Id == flag.Id, cancellationToken);
        if (retained is not null)
        {
            if (db.Entry(retained).Property<string>("RepositoryId").CurrentValue != repositoryId ||
                retained.Owner != flag.Owner || retained.RaisedBy != flag.RaisedBy ||
                !retained.DraftContentRevision.HasSameContent(flag.DraftContentRevision))
                throw new ArgumentException("This Flag ID already belongs to a different registration.");
            var number = await db.Set<FlagDisplayNumber>().SingleAsync(row => row.FlagId == flag.Id, cancellationToken);
            return Receipt(retained, number);
        }

        var revision = await AdmitRevisionAsync(db, repositoryId, flag.DraftContentRevision, cancellationToken);
        var entry = db.Entry(flag);
        entry.Property("RepositoryId").CurrentValue = repositoryId;
        entry.Property("RevisionId").CurrentValue = revision.Reference.RevisionId.Value;
        entry.Reference(item => item.DraftContentRevision).CurrentValue = revision;
        db.Add(flag);
        var display = new FlagDisplayNumber(flag.Id);
        db.Add(display);
        await db.SaveChangesAsync(cancellationToken);
        cancellationToken.ThrowIfCancellationRequested();
        try { transaction.Commit(); }
        catch (Exception error) when (error is SqliteException or IOException)
        {
            throw new FindingStorageException(FindingStorageFailure.OutcomeUnknown, "Flag registration outcome is uncertain. Retry with the same Flag ID.", error);
        }
        return Receipt(flag, display);
    }, cancellationToken);

    private static RegisteredFlag Receipt(Flag flag, FlagDisplayNumber display) => new(flag.Id.Value,
        FlagDisplayNumber.Format(display.Number), flag.State.ToString(), flag.DraftContentRevision.Content.Title,
        flag.DraftContentRevision.Content.Severity.DisplayValue, flag.DraftContentRevisionId.RevisionId.Value);
}
