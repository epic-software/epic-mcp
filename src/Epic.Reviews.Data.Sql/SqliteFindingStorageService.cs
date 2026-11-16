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
/// <param name="catalog">Publishes the workspace limit of this host and the repositories of its workspaces.</param>
public sealed class SqliteFindingStorageService(ReviewsUnitOfWork unitOfWork, IWorkspaceCatalogQueryService catalog) : IFindingStorageService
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

        ReviewsWriteTransaction transaction = await unitOfWork.BeginWriteAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            RetainedRegistration? retained = await transaction
                .ReadAsync(async session =>
                {
                    (FindingRegistrationReceiptRow Receipt, FindingRow Finding)? rows = await session.Findings
                        .FindRegistrationAsync(operationKey.Value, cancellationToken)
                        .ConfigureAwait(false);
                    return rows is { } found
                        ? new RetainedRegistration(found.Receipt.RequestFingerprint, FindingRowMapper.ToFinding(found.Finding))
                        : null;
                })
                .ConfigureAwait(false);
            return new RegistrationTransaction(transaction, operationKey.Value, repository, retained);
        }
        catch
        {
            await transaction.DisposeAsync().ConfigureAwait(false);
            throw;
        }
    }

    /// <inheritdoc/>
    public Task<RetainedFinding?> FindAsync(string id, CancellationToken cancellationToken)
    {
        return unitOfWork.ReadAsync(
            async session =>
            {
                string[]? repositories = catalog.ListHostRepositoryIds(cancellationToken);
                FindingRow? row = await session.Findings.FindAsync(id, repositories, cancellationToken).ConfigureAwait(false);
                if (row is null && ReviewDisplayIds.TryParseFinding(id, out long number))
                {
                    string? findingId = await session.Findings.FindIdByDisplayNumberAsync(number, cancellationToken).ConfigureAwait(false);
                    row = findingId is null
                        ? null
                        : await session.Findings.FindAsync(findingId, repositories, cancellationToken).ConfigureAwait(false);
                }

                if (row is null)
                {
                    return null;
                }

                var finding = FindingRowMapper.ToFinding(row);
                string? operationKey = await session.Findings.FindOperationKeyAsync(row.FindingId, cancellationToken).ConfigureAwait(false);
                PullRequestRow? observed = await session.PullRequests.FindLinkedAsync(row.PullRequestId, cancellationToken).ConfigureAwait(false);
                return new RetainedFinding(finding, operationKey, observed is null ? null : PullRequestRowMapper.ToPullRequest(observed));
            },
            cancellationToken);
    }

    /// <inheritdoc/>
    public Task<IReadOnlyList<FindingListing>> QueryAsync(string? text, CancellationToken cancellationToken)
    {
        return unitOfWork.ReadAsync<IReadOnlyList<FindingListing>>(
            async session =>
            {
                List<FindingListingRow> rows = await session.Findings
                    .ListAsync(text?.Trim() ?? "", catalog.ListHostRepositoryIds(cancellationToken), MaximumListings, cancellationToken)
                    .ConfigureAwait(false);
                return rows
                    .Select(row => new FindingListing(
                        new FindingId(row.FindingId),
                        row.OperationKey,
                        row.Title,
                        row.ShortDescription,
                        StoredInstant.Read(row.CreatedUtcTicks, row.CreatedOffsetMinutes)))
                    .ToArray();
            },
            cancellationToken);
    }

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
            async session =>
            {
                string findingId = id.Value;
                FindingRow row = await session.Findings
                    .FindAsync(findingId, catalog.ListHostRepositoryIds(cancellationToken), cancellationToken)
                    .ConfigureAwait(false)
                    ?? throw new ReviewNotFoundException($"Finding '{findingId}' does not exist.");
                var retained = FindingRowMapper.ToFinding(row);
                DomainFinding revised = retained.Revise(revision, updatedAt);
                if (ReferenceEquals(retained, revised))
                {
                    return false;
                }

                await session.Findings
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
            return catalog.ListHostRepositoryIds(cancellationToken);
        }
        catch (Exception error) when (ReviewStorageFailures.Translate(error) is { } translated)
        {
            throw translated;
        }
    }

    private sealed class RegistrationTransaction(ReviewsWriteTransaction transaction, string operationKey, string repositoryId, RetainedRegistration? retained)
        : IFindingRegistrationTransaction
    {
        /// <inheritdoc/>
        public RetainedRegistration? Retained => retained;

        /// <inheritdoc/>
        public Task CommitAsync(DomainFinding finding, ReadOnlyMemory<byte> fingerprint, PullRequest? pullRequest, CancellationToken cancellationToken)
        {
            ArgumentNullException.ThrowIfNull(finding);
            return transaction.CompleteAsync(
                async session =>
                {
                    PullRequestRow? observed = pullRequest is null
                        ? null
                        : await session.PullRequests.StageAsync(repositoryId, pullRequest, cancellationToken).ConfigureAwait(false);
                    await session.Findings.AddAsync(finding, repositoryId, observed?.PullRequestId, cancellationToken).ConfigureAwait(false);
                    session.Findings.AddReceipt(operationKey, fingerprint, finding);
                },
                UncertainRegistration,
                cancellationToken);
        }

        /// <inheritdoc/>
        public ValueTask DisposeAsync() => transaction.DisposeAsync();
    }
}
