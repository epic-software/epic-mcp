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
    public async Task<IFindingRegistrationTransaction> BeginRegistrationAsync(OperationKey operationKey, Guid repositoryId, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(operationKey);
        cancellationToken.ThrowIfCancellationRequested();
        string repository = StoredRepositoryId.Write(repositoryId);
        // A limited host must not admit, or replay a receipt for, a repository outside its workspaces. This is
        // decided before the writer lock is requested, so a refused request never waits for another writer.
        if (ReadHostRepositories(cancellationToken) is { } visible && !visible.Contains(repository))
        {
            throw new ReviewValidationException("Choose a repository registered in a workspace this Epic host may use.");
        }

        ReviewsDbContext db = await unitOfWork.BeginWriteAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            (FindingRegistrationReceiptRow Receipt, FindingRow Finding)? rows = await db.FindingStore.FindRegistrationAsync(operationKey.Value, cancellationToken).ConfigureAwait(false);
            RetainedRegistration? retained = rows is { } found
                ? new RetainedRegistration(found.Receipt.RequestFingerprint, FindingRowMapper.ToFinding(found.Finding))
                : null;
            return new RegistrationTransaction(db, operationKey.Value, repository, retained, catalog);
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

    /// <inheritdoc/>
    public Task<RetainedFinding?> FindAsync(string id, CancellationToken cancellationToken)
    {
        return unitOfWork.ReadAsync(
            async db =>
            {
                string[]? repositories = catalog.ListHostRepositoryIds(assignments, cancellationToken);
                FindingRow? row = await db.FindingStore.FindAsync(id, repositories, cancellationToken).ConfigureAwait(false);
                if (row is null && ReviewDisplayIds.TryParseFinding(id, out long number))
                {
                    string? findingId = await db.FindingStore.FindIdByDisplayNumberAsync(number, cancellationToken).ConfigureAwait(false);
                    row = findingId is null
                        ? null
                        : await db.FindingStore.FindAsync(findingId, repositories, cancellationToken).ConfigureAwait(false);
                }

                if (row is null)
                {
                    return null;
                }

                var finding = FindingRowMapper.ToFinding(row);
                string? operationKey = await db.FindingStore.FindOperationKeyAsync(row.FindingId, cancellationToken).ConfigureAwait(false);
                PullRequestRow? observed = await db.PullRequestStore.FindLinkedAsync(row.PullRequestId, cancellationToken).ConfigureAwait(false);
                return new RetainedFinding(finding, operationKey, observed is null ? null : PullRequestRowMapper.ToPullRequest(observed));
            },
            cancellationToken);
    }

    /// <inheritdoc/>
    public Task<IReadOnlyList<FindingListing>> QueryAsync(string? text, CancellationToken cancellationToken)
    {
        return unitOfWork.ReadAsync<IReadOnlyList<FindingListing>>(
            async db =>
            {
                List<FindingListingRow> rows = await db.FindingStore
                    .ListAsync(text?.Trim() ?? "", catalog.ListHostRepositoryIds(assignments, cancellationToken), MaximumListings, cancellationToken)
                    .ConfigureAwait(false);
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
        return unitOfWork.SaveAsync(
            async db =>
            {
                string findingId = id.Value;
                FindingRow row = await db.FindingStore
                    .FindAsync(findingId, catalog.ListHostRepositoryIds(assignments, cancellationToken), cancellationToken)
                    .ConfigureAwait(false)
                    ?? throw new ReviewNotFoundException($"Finding '{findingId}' does not exist.");
                var retained = FindingRowMapper.ToFinding(row);
                DomainFinding revised = retained.Revise(revision, updatedAt);
                if (ReferenceEquals(retained, revised))
                {
                    return false;
                }

                await db.FindingStore
                    .ReviseAsync(row, revised.CurrentContentRevision, revised.UpdatedAt, cancellationToken)
                    .ConfigureAwait(false);
                return true;
            },
            cancellationToken);
    }

    // The catalog belongs to another module. Outside an operation of the unit of work, a failure to read it is
    // translated here, so that a caller sees it as the storage failure it is.
    private string[]? ReadHostRepositories(CancellationToken cancellationToken)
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

    private sealed class RegistrationTransaction(ReviewsDbContext db, string operationKey, string repositoryId, RetainedRegistration? retained, IWorkspaceCatalogQueryService catalog)
        : IFindingRegistrationTransaction
    {
        /// <inheritdoc/>
        public RetainedRegistration? Retained => retained;

        /// <inheritdoc/>
        public async Task CommitAsync(DomainFinding finding, ReadOnlyMemory<byte> fingerprint, PullRequest? pullRequest, CancellationToken cancellationToken)
        {
            ArgumentNullException.ThrowIfNull(finding);
            try
            {
                PullRequestRow? observed = pullRequest is null
                    ? null
                    : await db.PullRequestStore.StageAsync(repositoryId, pullRequest, cancellationToken,
                        RepositoryAdmission.IsGitHubPin(catalog.FindRepository(StoredRepositoryId.Read(repositoryId), cancellationToken), pullRequest.TargetRepository)).ConfigureAwait(false);
                await db.FindingStore.AddAsync(finding, repositoryId, observed?.PullRequestId, cancellationToken).ConfigureAwait(false);
                db.FindingStore.AddReceipt(operationKey, fingerprint, finding);
                await ReviewsUnitOfWork.SaveAndCommitAsync(db, UncertainRegistration, cancellationToken).ConfigureAwait(false);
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
