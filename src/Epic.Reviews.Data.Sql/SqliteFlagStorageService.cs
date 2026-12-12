using Epic.Reviews.Contracts;
using Epic.Reviews.Data.Sql.RowMappers;
using Epic.Reviews.Data.Sql.Rows;
using Epic.Reviews.Data.Sql.StoredFormats;
using Epic.Reviews.Domain.Flag;
using Epic.Workspace.Contracts;
using RegistrationLease = Epic.Infra.Sqlite.SqliteUnitOfWork<Epic.Reviews.Data.Sql.ReviewsDbContext>.WriteLease;

namespace Epic.Reviews.Data.Sql;

/// <summary>
/// Retains raised Flags and their evidence revisions in SQLite.
/// </summary>
/// <remarks>Writers are serialized by the SQLite writer lock before they read, so a replay works across host processes.</remarks>
/// <param name="unitOfWork">Runs each operation with its own context and the shared failure policy.</param>
/// <param name="assignments">Supplies the configured review assignment authority.</param>
public sealed class SqliteFlagStorageService(ReviewsUnitOfWork unitOfWork, IWorkspaceRepositoryAssignments? assignments = null)
    : IFlagRegistrationStorageService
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
        return unitOfWork.ReadAsync(db => Load(db, flagId, cancellationToken)?.Retained,
            cancellationToken);
    }

    /// <summary>
    /// Acquires the writer lock before reading the registration so competing writers see the winner.
    /// </summary>
    /// <returns>A transaction the caller must dispose to release the writer lock.</returns>
    /// <exception cref="ReviewStorageException">Storage is unavailable or the retained registration is invalid.</exception>
    public Task<IFlagWriteTransaction> BeginAsync(FlagId flagId, CancellationToken cancellationToken, Guid? workspaceId = null)
    {
        ArgumentNullException.ThrowIfNull(flagId);
        Guid? catalogWorkspace = ReviewWriteScope.RequiresCatalogAssignment(assignments) ? workspaceId : null;
        return ReviewsUnitOfWork.CompleteAsync<IFlagWriteTransaction>(() => Begin(flagId, catalogWorkspace, cancellationToken));
    }

    private WriteTransaction Begin(FlagId flagId, Guid? workspaceId, CancellationToken cancellationToken)
    {
        RegistrationLease lease = unitOfWork.StageWrite(cancellationToken);
        try
        {
            LoadedFlag? loaded = Load(lease.Context, flagId, cancellationToken);
            cancellationToken.ThrowIfCancellationRequested();
            if (loaded is not null && workspaceId is { } owner && !ReviewWriteScope.OwnsRepository(lease.Context, owner, loaded.Row.RepositoryId))
            {
                throw new FlagNotFoundException(flagId.Value);
            }
            return new WriteTransaction(lease, loaded, workspaceId);
        }
        catch (Exception error)
        {
            lease.Dispose();
            if (ReviewStorageFailures.Translate(error) is { } translated)
            {
                throw translated;
            }
            throw;
        }
    }

    private static LoadedFlag? Load(ReviewsDbContext db, FlagId flagId, CancellationToken cancellationToken)
    {
        FlagRow? row = db.FlagStore.Find(flagId.Value, repositories: null, cancellationToken);
        if (row is null)
        {
            return null;
        }

        long number = db.FlagStore.FindDisplayNumber(row.FlagId, cancellationToken);
        var retained = new RetainedFlag(FlagRowMapper.ToFlag(row), row.RepositoryId, number);
        string initialId = RegisterFlag.InitialRevisionId(flagId);
        if (row.RevisionId != initialId)
        {
            cancellationToken.ThrowIfCancellationRequested();
            ContentRevisionRow initial = db.ContentRevisions.Find(row.RepositoryId, initialId)
                ?? throw new InvalidDataException("The original Flag registration revision is missing.");
            retained = retained with { RegistrationRevision = RevisionRowMapper.ToRevision(initial) };
        }

        return new LoadedFlag(row, retained);
    }

    // The row of a retained Flag together with the aggregate that was rebuilt from it.
    private sealed record LoadedFlag(FlagRow Row, RetainedFlag Retained);

    private sealed class WriteTransaction(RegistrationLease lease, LoadedFlag? loaded, Guid? workspaceId) : IFlagWriteTransaction
    {
        /// <inheritdoc/>
        public RetainedFlag? Retained => loaded?.Retained;

        /// <inheritdoc/>
        public Task<long> AddAsync(Guid repositoryId, Flag flag, CancellationToken cancellationToken)
        {
            ArgumentNullException.ThrowIfNull(flag);
            return ReviewsUnitOfWork.CompleteAsync(() => lease.Commit(db =>
            {
                if (workspaceId is { } owner)
                {
                    ReviewWriteScope.RequireRepository(db, owner, repositoryId);
                }
                return db.FlagStore.Add(flag, repositoryId, cancellationToken);
            },
                (error, phase) => ReviewStorageFailures.TranslateWrite(error, phase, UncertainRegistration), cancellationToken).Number);
        }

        /// <inheritdoc/>
        public Task ReplaceRevisionAsync(Flag revised, CancellationToken cancellationToken)
        {
            ArgumentNullException.ThrowIfNull(revised);
            FlagRow row = loaded?.Row ?? throw new InvalidOperationException("Only a retained Flag can be revised.");
            return ReviewsUnitOfWork.CompleteAsync(() => lease.Commit(db =>
            {
                db.FlagStore.ReplaceRevision(row, revised, cancellationToken);
                return true;
            }, (error, phase) => ReviewStorageFailures.TranslateWrite(error, phase, UncertainRevision), cancellationToken));
        }

        /// <inheritdoc/>
        public ValueTask DisposeAsync()
        {
            lease.Dispose();
            return ValueTask.CompletedTask;
        }
    }
}
