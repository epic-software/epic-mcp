using Epic.Reviews.Contracts;
using Epic.Reviews.Data.Sql.RowMappers;
using Epic.Reviews.Data.Sql.Rows;
using Epic.Reviews.Data.Sql.StoredFormats;
using Epic.Reviews.Domain.Flag;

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
        ReviewsWriteTransaction transaction = await unitOfWork.BeginWriteAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            LoadedFlag? loaded = await transaction
                .ReadAsync(async session =>
                {
                    FlagRow? row = await session.Flags.FindAsync(flagId.Value, repositories: null, cancellationToken).ConfigureAwait(false);
                    if (row is null)
                    {
                        return null;
                    }

                    long displayNumber = await session.Flags.FindDisplayNumberAsync(row.FlagId, cancellationToken).ConfigureAwait(false);
                    var retained = new RetainedFlag(FlagRowMapper.ToFlag(row), StoredRepositoryId.Read(row.RepositoryId), displayNumber);
                    return new LoadedFlag(row, retained);
                })
                .ConfigureAwait(false);
            return new WriteTransaction(transaction, loaded);
        }
        catch
        {
            await transaction.DisposeAsync().ConfigureAwait(false);
            throw;
        }
    }

    // The row of a retained Flag together with the aggregate that was rebuilt from it.
    private sealed record LoadedFlag(FlagRow Row, RetainedFlag Retained);

    private sealed class WriteTransaction(ReviewsWriteTransaction transaction, LoadedFlag? loaded) : IFlagWriteTransaction
    {
        /// <inheritdoc/>
        public RetainedFlag? Retained => loaded?.Retained;

        /// <inheritdoc/>
        public async Task<long> AddAsync(Guid repositoryId, Flag flag, CancellationToken cancellationToken)
        {
            ArgumentNullException.ThrowIfNull(flag);
            FlagDisplayNumberRow display = await transaction
                .CompleteAsync(
                    session => session.Flags.AddAsync(flag, StoredRepositoryId.Write(repositoryId), cancellationToken),
                    UncertainRegistration,
                    cancellationToken)
                .ConfigureAwait(false);
            // The database assigned the number when the row was saved.
            return display.Number;
        }

        /// <inheritdoc/>
        public Task ReplaceRevisionAsync(Flag revised, CancellationToken cancellationToken)
        {
            ArgumentNullException.ThrowIfNull(revised);
            FlagRow row = loaded?.Row ?? throw new InvalidOperationException("Only a retained Flag can be revised.");
            return transaction.CompleteAsync(
                session => session.Flags.ReplaceRevisionAsync(row, revised, cancellationToken),
                UncertainRevision,
                cancellationToken);
        }

        /// <inheritdoc/>
        public ValueTask DisposeAsync() => transaction.DisposeAsync();
    }
}
