using Epic.Reviews.Contracts;
using Epic.Reviews.Domain.Flag;
using Microsoft.EntityFrameworkCore;

namespace Epic.Reviews.Data.Sql;

/// <summary>
/// Retains raised Flags and their evidence revisions in SQLite.
/// </summary>
/// <remarks>Writers are serialized by the SQLite writer lock before they read, so a replay works across host processes.</remarks>
/// <param name="unitOfWork">Runs each operation with its own context and the shared failure policy.</param>
public sealed class SqliteFlagStorageService(ReviewsUnitOfWork unitOfWork) : IFlagRegistrationStorageService
{
    private const string UncertainRegistration = "Flag registration outcome is uncertain. Retry with the same Flag ID.";
    private const string UncertainRevision = "Flag revision outcome is uncertain. Retry the same Flag and revision identity.";

    /// <inheritdoc/>
    public async Task<IFlagWriteTransaction> BeginAsync(FlagId flagId, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(flagId);
        ReviewsWriteTransaction transaction = await unitOfWork.BeginWriteAsync(cancellationToken);
        try
        {
            (FlagRow Row, RetainedFlag Flag)? retained = await transaction.ReadAsync(session => FindAsync(session, flagId.Value, cancellationToken));
            return new WriteTransaction(transaction, retained?.Row, retained?.Flag);
        }
        catch
        {
            await transaction.DisposeAsync();
            throw;
        }
    }

    private static async Task<(FlagRow Row, RetainedFlag Flag)?> FindAsync(ReviewsSession session, string flagId, CancellationToken cancellationToken)
    {
        FlagRow? row = await session.Db.Set<FlagRow>()
            .Include(flag => flag.Revision)
            .Include(flag => flag.Decision)
            .SingleOrDefaultAsync(flag => flag.FlagId == flagId, cancellationToken);
        if (row is null)
        {
            return null;
        }

        long displayNumber = await session.Db.Set<FlagDisplayNumberRow>()
            .Where(display => display.FlagId == flagId)
            .Select(display => display.Number)
            .SingleAsync(cancellationToken);
        if (!Guid.TryParseExact(row.RepositoryId, "D", out Guid repositoryId))
        {
            throw new InvalidDataException("Stored Flag names an invalid repository.");
        }

        return (row, new RetainedFlag(ReviewRowMapper.ToFlag(row), repositoryId, displayNumber));
    }

    private sealed class WriteTransaction(ReviewsWriteTransaction transaction, FlagRow? retainedRow, RetainedFlag? retained) : IFlagWriteTransaction
    {
        public RetainedFlag? Retained => retained;

        public async Task<long> AddAsync(Guid repositoryId, Flag flag, CancellationToken cancellationToken)
        {
            ArgumentNullException.ThrowIfNull(flag);
            var display = new FlagDisplayNumberRow { FlagId = flag.Id.Value };
            await transaction.CompleteAsync(async session =>
            {
                string repository = repositoryId.ToString("D");
                await session.Revisions.AdmitAsync(repository, flag.DraftContentRevision, cancellationToken);
                session.Db.Add(ReviewRowMapper.ToRow(flag, repository));
                session.Db.Add(display);
            }, UncertainRegistration, cancellationToken);
            return display.Number;
        }

        public Task ReplaceRevisionAsync(Flag revised, CancellationToken cancellationToken)
        {
            ArgumentNullException.ThrowIfNull(revised);
            FlagRow row = retainedRow ?? throw new InvalidOperationException("Only a retained Flag can be revised.");
            return transaction.CompleteAsync(async session =>
            {
                string nextRevisionId = revised.DraftContentRevisionId.RevisionId.Value;
                await session.Revisions.AdmitAsync(row.RepositoryId, revised.DraftContentRevision, cancellationToken);
                // The new revision row must exist before the pointer can reference it.
                await session.Db.SaveChangesAsync(cancellationToken);
                // The pointer is part of a key that decisions reference, so it is moved by a guarded statement, not through change tracking.
                int moved = await session.Db.Set<FlagRow>()
                    .Where(flag => flag.FlagId == row.FlagId
                        && flag.RepositoryId == row.RepositoryId
                        && flag.RevisionId == row.RevisionId
                        && flag.State == nameof(FlagState.Raised))
                    .ExecuteUpdateAsync(update => update.SetProperty(flag => flag.RevisionId, nextRevisionId), cancellationToken);
                if (moved != 1)
                {
                    throw new ReviewConflictException("Flag evidence no longer matches the selected revision.");
                }
            }, UncertainRevision, cancellationToken);
        }

        public ValueTask DisposeAsync() => transaction.DisposeAsync();
    }
}
