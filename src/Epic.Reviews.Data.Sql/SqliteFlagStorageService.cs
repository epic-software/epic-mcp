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

    /// <summary>
    /// Reads a committed registration without acquiring the SQLite writer lock.
    /// </summary>
    /// <exception cref="ReviewStorageException">Storage is unavailable or the retained registration is invalid.</exception>
    public Task<RetainedFlag?> FindAsync(FlagId flagId, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(flagId);
        return unitOfWork.ReadAsync(async db => (await LoadAsync(db, flagId, cancellationToken).ConfigureAwait(false))?.Retained,
            cancellationToken);
    }

    /// <summary>
    /// Acquires the writer lock before reading the registration so competing writers see the winner.
    /// </summary>
    /// <returns>A transaction the caller must dispose to release the writer lock.</returns>
    /// <exception cref="ReviewStorageException">Storage is unavailable or the retained registration is invalid.</exception>
    public async Task<IFlagWriteTransaction> BeginAsync(FlagId flagId, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(flagId);
        ReviewsDbContext db = await unitOfWork.BeginWriteAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            return new WriteTransaction(db, await LoadAsync(db, flagId, cancellationToken).ConfigureAwait(false));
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

    private static async Task<LoadedFlag?> LoadAsync(ReviewsDbContext db, FlagId flagId, CancellationToken cancellationToken)
    {
        FlagRow? row = await db.FlagStore.FindAsync(flagId.Value, repositories: null, cancellationToken).ConfigureAwait(false);
        if (row is null)
        {
            return null;
        }

        long number = await db.FlagStore.FindDisplayNumberAsync(row.FlagId, cancellationToken).ConfigureAwait(false);
        var retained = new RetainedFlag(FlagRowMapper.ToFlag(row), StoredRepositoryId.Read(row.RepositoryId), number);
        string initialId = RegisterFlag.InitialRevisionId(flagId);
        if (row.RevisionId != initialId)
        {
            ContentRevisionRow initial = await db.ContentRevisions.FindAsync([row.RepositoryId, initialId], cancellationToken).ConfigureAwait(false)
                ?? throw new InvalidDataException("The original Flag registration revision is missing.");
            retained = retained with { RegistrationRevision = RevisionRowMapper.ToRevision(initial) };
        }

        return new LoadedFlag(row, retained);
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
