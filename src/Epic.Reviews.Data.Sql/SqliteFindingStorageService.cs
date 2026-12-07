using Epic.Reviews.Contracts;
using Epic.Reviews.Data.Sql.Projections;
using Epic.Reviews.Data.Sql.RowMappers;
using Epic.Reviews.Data.Sql.Rows;
using Epic.Reviews.Data.Sql.StoredFormats;
using Epic.Reviews.Domain;
using Epic.Reviews.Domain.Base;
using Epic.Reviews.Domain.PullRequests;
using Epic.Workspace.Contracts;
using DomainFinding = Epic.Reviews.Domain.Finding;
using RegistrationLease = Epic.Infra.Sqlite.SqliteUnitOfWork<Epic.Reviews.Data.Sql.ReviewsDbContext>.WriteLease;

namespace Epic.Reviews.Data.Sql;

/// <summary>
/// Retains and reads Findings in SQLite.
/// </summary>
/// <remarks>
/// Registration is serialized by the SQLite writer lock, so a replay works across host processes. A host
/// limited to selected workspaces reads and admits only Findings of repositories in those workspaces.
/// </remarks>
/// <param name="unitOfWork">Runs each operation with its own context and the shared failure policy.</param>
/// <param name="catalog">Publishes the host workspace limit and repository metadata.</param>
/// <param name="assignments">Resolves the repositories in each permitted workspace.</param>
public sealed class SqliteFindingStorageService(ReviewsUnitOfWork unitOfWork, IWorkspaceCatalogQueryService catalog,
    ReviewsWorkspaceAssignments assignments) : IFindingStorageService, IFindingRevisionStorageService
{
    private const int MaximumListings = 100;
    private const string UncertainRegistration = "Registration outcome is uncertain. Reconcile using the same operation key.";

    /// <inheritdoc/>
    public Task<IFindingRegistrationTransaction> BeginRegistrationAsync(OperationKey operationKey, Guid repositoryId, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(operationKey);
        return ReviewsUnitOfWork.CompleteAsync<IFindingRegistrationTransaction>(() => BeginRegistration(operationKey, repositoryId, cancellationToken));
    }

    private RegistrationTransaction BeginRegistration(OperationKey operationKey, Guid repositoryId, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        // A limited host must not admit, or replay a receipt for, a repository outside its workspaces. This is
        // decided before the writer lock is requested, so a refused request never waits for another writer.
        if (ReadHostRepositories(cancellationToken) is { } visible && !visible.Contains(repositoryId))
        {
            throw new ReviewValidationException("Choose a repository registered in a workspace this Epic host may use.");
        }

        RegistrationLease lease = unitOfWork.StageWrite(cancellationToken);
        try
        {
            (FindingRegistrationReceiptRow Receipt, FindingRow Finding)? rows = lease.Context.FindingStore.FindRegistration(operationKey.Value, cancellationToken);
            RetainedRegistration? retained = rows is { } found
                ? new RetainedRegistration(found.Receipt.RequestFingerprint, FindingRowMapper.ToFinding(found.Finding))
                : null;
            cancellationToken.ThrowIfCancellationRequested();
            return new RegistrationTransaction(lease, operationKey.Value, repositoryId, retained, catalog);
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

    /// <inheritdoc/>
    public Task<RetainedFinding?> FindAsync(string id, CancellationToken cancellationToken)
    {
        return unitOfWork.ReadAsync<RetainedFinding?>(
            db =>
            {
                Guid[]? repositories = catalog.ListHostRepositoryIds(assignments, cancellationToken);
                FindingRow? row = db.FindingStore.Find(id, repositories, cancellationToken);
                if (row is null && ReviewDisplayIds.TryParseFinding(id, out long number))
                {
                    string? findingId = db.FindingStore.FindIdByDisplayNumber(number, cancellationToken);
                    row = findingId is null
                        ? null
                        : db.FindingStore.Find(findingId, repositories, cancellationToken);
                }

                if (row is null)
                {
                    return null;
                }

                var finding = FindingRowMapper.ToFinding(row);
                string? operationKey = db.FindingStore.FindOperationKey(row.FindingId, cancellationToken);
                PullRequestRow? observed = db.PullRequestStore.FindLinked(row.PullRequestId, cancellationToken);
                return new RetainedFinding(finding, operationKey, observed is null ? null : PullRequestRowMapper.ToPullRequest(observed));
            },
            cancellationToken);
    }

    /// <inheritdoc/>
    public Task<IReadOnlyList<FindingListing>> QueryAsync(string? text, CancellationToken cancellationToken)
    {
        return unitOfWork.ReadAsync<IReadOnlyList<FindingListing>>(
            db =>
            {
                List<FindingListingRow> rows = db.FindingStore
                    .List(text?.Trim() ?? "", catalog.ListHostRepositoryIds(assignments, cancellationToken), MaximumListings, cancellationToken);
                return rows
                    .Select(row => new FindingListing(
                        new FindingId(row.FindingId),
                        row.OperationKey,
                        row.Title,
                        row.ShortDescription,
                        row.CreatedUtc))
                    .ToArray();
            },
            cancellationToken);
    }

    /// <summary>
    /// Advances the retained Finding revision atomically while preserving its initial evidence.
    /// </summary>
    /// <inheritdoc/>
    /// <remarks>
    /// The update states the row version it read. A writer that lost to another one changes nothing and is told
    /// to reload.
    /// </remarks>
    public Task<bool> ReviseAsync(FindingId id, ConcernContentRevision revision, DateTimeOffset updatedAt, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(id);
        ArgumentNullException.ThrowIfNull(revision);
        return unitOfWork.SaveAsync<bool>(
            db =>
            {
                string findingId = id.Value;
                FindingRow row = db.FindingStore
                    .Find(findingId, catalog.ListHostRepositoryIds(assignments, cancellationToken), cancellationToken)
                    ?? throw new ReviewNotFoundException($"Finding '{findingId}' does not exist.");
                var retained = FindingRowMapper.ToFinding(row);
                DomainFinding revised = retained.Revise(revision, updatedAt);
                if (ReferenceEquals(retained, revised))
                {
                    return new(false, HasWrite: false);
                }

                db.FindingStore
                    .Revise(row, revised.CurrentContentRevision, revised.UpdatedAt, cancellationToken);
                return new(true, HasWrite: true);
            },
            "The Finding revision outcome is uncertain. Read the Finding before retrying the same revision.", cancellationToken);
    }

    // The catalog belongs to another module. Outside an operation of the unit of work, a failure to read it is
    // translated here, so that a caller sees it as the storage failure it is.
    private Guid[]? ReadHostRepositories(CancellationToken cancellationToken)
    {
        try
        {
            return catalog.ListHostRepositoryIds(assignments, cancellationToken);
        }
        catch (Exception error) when (ReviewStorageFailures.Translate(error) is { } translated)
        {
            throw translated;
        }
    }

    private sealed class RegistrationTransaction(RegistrationLease lease, string operationKey, Guid repositoryId, RetainedRegistration? retained, IWorkspaceCatalogQueryService catalog)
        : IFindingRegistrationTransaction
    {
        /// <inheritdoc/>
        public RetainedRegistration? Retained => retained;

        /// <inheritdoc/>
        public Task CommitAsync(DomainFinding finding, ReadOnlyMemory<byte> fingerprint, PullRequest? pullRequest, CancellationToken cancellationToken)
        {
            ArgumentNullException.ThrowIfNull(finding);
            return ReviewsUnitOfWork.CompleteAsync(() => lease.Commit(db =>
            {
                PullRequestRow? observed = pullRequest is null
                    ? null
                    : db.PullRequestStore.Stage(repositoryId, pullRequest, cancellationToken,
                        RepositoryAdmission.IsGitHubPin(catalog.FindRepository(repositoryId, cancellationToken), pullRequest.TargetRepository));
                db.FindingStore.Add(finding, repositoryId, observed?.PullRequestId, cancellationToken);
                db.FindingStore.AddReceipt(operationKey, fingerprint, finding);
                return true;
            }, (error, phase) => ReviewStorageFailures.TranslateWrite(error, phase, UncertainRegistration), cancellationToken));
        }

        /// <inheritdoc/>
        public ValueTask DisposeAsync()
        {
            lease.Dispose();
            return ValueTask.CompletedTask;
        }
    }
}
