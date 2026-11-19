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
        ReviewsDbContext db = await unitOfWork.BeginWriteAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            FlagRow? row = await db.FlagStore.FindAsync(flagId.Value, repositories: null, cancellationToken).ConfigureAwait(false);
            LoadedFlag? loaded = null;
            if (row is not null)
            {
                long number = await db.FlagStore.FindDisplayNumberAsync(row.FlagId, cancellationToken).ConfigureAwait(false);
                loaded = new LoadedFlag(row, new RetainedFlag(FlagRowMapper.ToFlag(row), StoredRepositoryId.Read(row.RepositoryId), number));
            }

            return new WriteTransaction(db, loaded);
        }
        catch (Exception error)
        {
            await db.DisposeAsync().ConfigureAwait(false);
            if (ReviewStorageFailures.Translate(error) is { } translated)
            {
                throw translated;
            }
            throw;
        }
    }

    // The row of a retained Flag together with the aggregate that was rebuilt from it.
    private sealed record LoadedFlag(FlagRow Row, RetainedFlag Retained);

    private sealed class WriteTransaction(ReviewsDbContext db, LoadedFlag? loaded) : IFlagWriteTransaction
    {
        /// <inheritdoc/>
        public RetainedFlag? Retained => loaded?.Retained;

        /// <inheritdoc/>
        public async Task<long> AddAsync(Guid repositoryId, Flag flag, CancellationToken cancellationToken)
        {
            ArgumentNullException.ThrowIfNull(flag);
            try
            {
                FlagDisplayNumberRow display = await db.FlagStore.AddAsync(flag, StoredRepositoryId.Write(repositoryId), cancellationToken).ConfigureAwait(false);
                await ReviewsUnitOfWork.SaveAndCommitAsync(db, UncertainRegistration, cancellationToken).ConfigureAwait(false);
                return display.Number;
            }
            catch (Exception error) when (ReviewStorageFailures.Translate(error) is { } translated)
            {
                throw translated;
            }
        }

        /// <inheritdoc/>
        public async Task ReplaceRevisionAsync(Flag revised, CancellationToken cancellationToken)
        {
            ArgumentNullException.ThrowIfNull(revised);
            FlagRow row = loaded?.Row ?? throw new InvalidOperationException("Only a retained Flag can be revised.");
            try
            {
                await db.FlagStore.ReplaceRevisionAsync(row, revised, cancellationToken).ConfigureAwait(false);
                await ReviewsUnitOfWork.SaveAndCommitAsync(db, UncertainRevision, cancellationToken).ConfigureAwait(false);
            }
            catch (Exception error) when (ReviewStorageFailures.Translate(error) is { } translated)
            {
                throw translated;
            }
        }

        /// <inheritdoc/>
        public ValueTask DisposeAsync() => db.DisposeAsync();
    }
}
