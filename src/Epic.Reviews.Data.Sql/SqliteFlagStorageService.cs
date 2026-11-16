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
    public Task<IFlagWriteTransaction> BeginAsync(FlagId flagId, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(flagId);
        return unitOfWork.BeginWriteAsync<(FlagRow Row, RetainedFlag Flag)?, IFlagWriteTransaction>(
            async session =>
            {
                string id = flagId.Value;
                FlagRow? row = await session.Flags.WithDecision()
                    .SingleOrDefaultAsync(flag => flag.FlagId == id, cancellationToken)
                    .ConfigureAwait(false);
                if (row is null)
                {
                    return null;
                }

                long displayNumber = await session.Flags.DisplayNumberAsync(id, cancellationToken).ConfigureAwait(false);
                return (row, new RetainedFlag(FlagRowMapper.ToFlag(row), StoredRepositoryId.Read(row.RepositoryId), displayNumber));
            },
            (transaction, retained) => new WriteTransaction(transaction, retained?.Row, retained?.Flag),
            cancellationToken);
    }

    private sealed class WriteTransaction(ReviewsTransaction transaction, FlagRow? retainedRow, RetainedFlag? retained) : IFlagWriteTransaction
    {
        public RetainedFlag? Retained => retained;

        public async Task<long> AddAsync(Guid repositoryId, Flag flag, CancellationToken cancellationToken)
        {
            ArgumentNullException.ThrowIfNull(flag);
            var display = new FlagDisplayNumberRow { FlagId = flag.Id.Value };
            await transaction.CompleteAsync(
                async session =>
                {
                    string repository = StoredRepositoryId.Write(repositoryId);
                    await session.Revisions.AdmitAsync(repository, flag.DraftContentRevision, cancellationToken).ConfigureAwait(false);
                    session.Db.Flags.Add(FlagRowMapper.ToRow(flag, repository));
                    session.Db.FlagDisplayNumbers.Add(display);
                },
                UncertainRegistration,
                cancellationToken).ConfigureAwait(false);
            // The database assigned the number when the row was saved.
            return display.Number;
        }

        public Task ReplaceRevisionAsync(Flag revised, CancellationToken cancellationToken)
        {
            ArgumentNullException.ThrowIfNull(revised);
            FlagRow row = retainedRow ?? throw new InvalidOperationException("Only a retained Flag can be revised.");
            return transaction.CompleteAsync(
                async session =>
                {
                    await session.Revisions.AdmitAsync(row.RepositoryId, revised.DraftContentRevision, cancellationToken).ConfigureAwait(false);
                    // The new revision row must exist before the pointer can reference it.
                    await session.Db.SaveChangesAsync(cancellationToken).ConfigureAwait(false);
                    await session.Flags
                        .MoveRevisionAsync(row, revised.DraftContentRevisionId.RevisionId.Value, cancellationToken)
                        .ConfigureAwait(false);
                },
                UncertainRevision,
                cancellationToken);
        }

        public ValueTask DisposeAsync() => transaction.DisposeAsync();
    }
}
