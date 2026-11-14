using Epic.Reviews.Contracts;
using Epic.Reviews.Domain.Flag;
using Epic.Workspace.Contracts;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.ChangeTracking;
using Microsoft.EntityFrameworkCore.Storage;
using DomainFinding = Epic.Reviews.Domain.Finding;

namespace Epic.Reviews.Data.Sql;

/// <summary>
/// Owns SQL lifetime and atomicity while the application chooses the decision.
/// </summary>
public sealed class SqliteFlagDecisionStorageService(IDbContextFactory<ReviewsDbContext> factory, IWorkspaceCatalogQueryService catalog) : IFlagDecisionStorageService
{
    /// <inheritdoc/>
    public async Task<IFlagDecisionTransaction> BeginAsync(Guid workspaceId, FlagId flagId, CancellationToken cancellationToken)
    {
        ReviewsDbContext db = await factory.CreateDbContextAsync(cancellationToken);
        SqliteTransaction? transaction = null;
        IDbContextTransaction? enlistment = null;
        try
        {
            await db.Database.OpenConnectionAsync(cancellationToken);
            transaction = ((SqliteConnection)db.Database.GetDbConnection()).BeginTransaction(deferred: false);
            enlistment = db.Database.UseTransaction(transaction)!;
            var repositories = catalog.ListRepositories(workspaceId, cancellationToken: cancellationToken)
                .Select(row => row.RepositoryId.ToString("D")).ToArray();
            Flag flag = await db.Set<Flag>().Include(x => x.Decision).Include(x => x.DraftContentRevision)
                .SingleOrDefaultAsync(x => x.Id == flagId && repositories.Contains(EF.Property<string>(x, "RepositoryId")), cancellationToken)
                ?? throw new FlagNotFoundException(flagId.Value);
            return new DecisionTransaction(db, transaction, enlistment, flag);
        }
        catch (Exception error)
        {
            if (enlistment is not null)
            {
                await enlistment.DisposeAsync();
            }

            transaction?.Dispose();
            await db.DisposeAsync();
            if (error is SqliteException or IOException or InvalidDataException)
            {
                throw new ReviewStorageException(ReviewStorageFailure.Unavailable, "The review store is unavailable.", error);
            }

            throw;
        }
    }

    private sealed class DecisionTransaction(ReviewsDbContext db, SqliteTransaction transaction, IDbContextTransaction enlistment, Flag flag) : IFlagDecisionTransaction
    {
        public Flag Flag => flag;

        public async Task CommitAsync(Flag decided, DomainFinding? finding, CancellationToken cancellationToken)
        {
            EntityEntry<Flag> entry = db.Entry(flag);
            var repositoryId = entry.Property<string>("RepositoryId").CurrentValue!;
            if (finding is not null)
            {
                DomainFinding retained = await SqliteFindingStorageService.AddFindingAsync(db, finding, cancellationToken, repositoryId);
                db.Entry(retained).Property("PullRequestId").CurrentValue = entry.Property<string?>("PullRequestId").CurrentValue;
            }
            entry.CurrentValues.SetValues(decided);
            EntityEntry<FlagDecision> decision = db.Entry(decided.Decision!);
            decision.Property("FlagId").CurrentValue = flag.Id;
            decision.Property("RepositoryId").CurrentValue = repositoryId;
            decision.Property("ReviewedRevisionId").CurrentValue = entry.Property<string>("RevisionId").CurrentValue!;
            decision.State = EntityState.Added;
            entry.Reference(x => x.Decision).CurrentValue = decided.Decision;
            try { await db.SaveChangesAsync(cancellationToken); }
            catch (Exception error) when (error is DbUpdateException or SqliteException or IOException)
            {
                throw new ReviewStorageException(ReviewStorageFailure.Unavailable, "The review decision could not be saved.", error);
            }
            try { await transaction.CommitAsync(cancellationToken); }
            catch (Exception error) when (error is SqliteException or IOException)
            {
                throw new ReviewStorageException(ReviewStorageFailure.OutcomeUnknown, "The decision outcome is uncertain. Retry the same verdict to reconcile it.", error);
            }
        }

        public async ValueTask DisposeAsync()
        {
            await enlistment.DisposeAsync();
            await transaction.DisposeAsync();
            await db.DisposeAsync();
        }
    }
}
