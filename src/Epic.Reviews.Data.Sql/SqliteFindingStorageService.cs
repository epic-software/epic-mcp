using Epic.Reviews.Contracts;
using Epic.Reviews.Domain;
using Epic.Reviews.Domain.Base;
using Epic.Reviews.Domain.PullRequests;
using Epic.Workspace.Contracts;
using Microsoft.EntityFrameworkCore;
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
        string repository = repositoryId.ToString("D");
        // A limited host must not admit, or replay a receipt for, a repository outside its workspaces.
        if (VisibleRepositories(cancellationToken) is { } visible && !visible.Contains(repository))
        {
            throw new ReviewValidationException("Choose a repository registered in a workspace this Epic host may use.");
        }

        ReviewsWriteTransaction transaction = await unitOfWork.BeginWriteAsync(cancellationToken);
        try
        {
            RetainedRegistration? retained = await transaction.ReadAsync(session => FindRegistrationAsync(session, operationKey.Value, cancellationToken));
            return new RegistrationTransaction(transaction, operationKey.Value, repository, retained);
        }
        catch
        {
            await transaction.DisposeAsync();
            throw;
        }
    }

    /// <inheritdoc/>
    public Task<RetainedFinding?> FindAsync(string id, CancellationToken cancellationToken) => unitOfWork.ReadAsync(async session =>
    {
        IQueryable<FindingRow> visible = Visible(session.Findings.WithEvidence(), VisibleRepositories(cancellationToken));
        FindingRow? row = await visible.SingleOrDefaultAsync(candidate => candidate.FindingId == id, cancellationToken);
        if (row is null && ReviewDisplayIds.TryParseFinding(id, out long number))
        {
            string? findingId = await session.Db.Set<FindingDisplayNumberRow>()
                .Where(display => display.Number == number)
                .Select(display => display.FindingId)
                .SingleOrDefaultAsync(cancellationToken);
            row = findingId is null ? null : await visible.SingleOrDefaultAsync(candidate => candidate.FindingId == findingId, cancellationToken);
        }

        if (row is null)
        {
            return null;
        }

        var finding = ReviewRowMapper.ToFinding(row);
        string? operationKey = await session.Db.Set<FindingRegistrationReceiptRow>()
            .Where(receipt => receipt.FindingId == row.FindingId)
            .Select(receipt => receipt.OperationKey)
            .SingleOrDefaultAsync(cancellationToken);
        PullRequestRow? observed = row.PullRequestId is null
            ? null
            : await session.Db.Set<PullRequestRow>().SingleAsync(pullRequest => pullRequest.PullRequestId == row.PullRequestId, cancellationToken);
        return new RetainedFinding(finding, operationKey, observed is null ? null : ReviewRowMapper.ToPullRequest(observed));
    }, cancellationToken);

    /// <inheritdoc/>
    public Task<IReadOnlyList<FindingListing>> QueryAsync(string? text, CancellationToken cancellationToken) => unitOfWork.ReadAsync<IReadOnlyList<FindingListing>>(async session =>
    {
        string term = text?.Trim() ?? "";
        IQueryable<FindingRow> findings = Visible(session.Db.Set<FindingRow>().AsNoTracking(), VisibleRepositories(cancellationToken));
        if (term.Length != 0)
        {
            findings = findings.Where(finding => ReviewTextSearch.Contains(finding.CurrentRevision!.Title, term)
                || ReviewTextSearch.Contains(finding.CurrentRevision!.ShortDescription, term));
        }

        var rows = await (from finding in findings
                          join receipt in session.Db.Set<FindingRegistrationReceiptRow>() on finding.FindingId equals receipt.FindingId into receipts
                          from receipt in receipts.DefaultIfEmpty()
                          orderby finding.CreatedUtcTicks descending, finding.FindingId
                          select new
                          {
                              finding.FindingId,
                              finding.CurrentRevision!.Title,
                              finding.CurrentRevision!.ShortDescription,
                              finding.CreatedUtcTicks,
                              finding.CreatedOffsetMinutes,
                              OperationKey = receipt == null ? null : receipt.OperationKey
                          })
            .Take(MaximumListings).ToListAsync(cancellationToken);
        return rows.Select(row => new FindingListing(new FindingId(row.FindingId), row.OperationKey, row.Title, row.ShortDescription,
            StoredInstant.Read(row.CreatedUtcTicks, row.CreatedOffsetMinutes))).ToArray();
    }, cancellationToken);

    /// <inheritdoc/>
    /// <remarks>
    /// The update states the row version it read. A writer that lost to another one changes nothing and is told
    /// to reload.
    /// </remarks>
    public Task<bool> ReviseAsync(FindingId id, ConcernContentRevision revision, DateTimeOffset updatedAt, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(id);
        ArgumentNullException.ThrowIfNull(revision);
        return unitOfWork.SaveAsync(async session =>
        {
            string findingId = id.Value;
            FindingRow row = await Visible(session.Findings.WithEvidence(), VisibleRepositories(cancellationToken))
                .SingleOrDefaultAsync(candidate => candidate.FindingId == findingId, cancellationToken)
                ?? throw new ReviewNotFoundException($"Finding '{findingId}' does not exist.");
            var retained = ReviewRowMapper.ToFinding(row);
            DomainFinding revised = retained.Revise(revision, updatedAt);
            if (ReferenceEquals(retained, revised))
            {
                return false;
            }

            ContentRevisionRow current = await session.Revisions.AdmitAsync(row.RepositoryId, revised.CurrentContentRevision, cancellationToken);
            row.CurrentRevision = current;
            row.CurrentRevisionId = current.RevisionId;
            row.UpdatedUtcTicks = StoredInstant.Ticks(revised.UpdatedAt);
            row.UpdatedOffsetMinutes = StoredInstant.OffsetMinutes(revised.UpdatedAt);
            row.Version = checked(row.Version + 1);
            return true;
        }, cancellationToken);
    }

    /// <summary>
    /// Resolves the repositories a limited host may read Findings for.
    /// </summary>
    /// <returns>Catalog repository IDs of the permitted workspaces, or null when the host is not limited.</returns>
    /// <remarks>
    /// Finding reads carry no workspace, so an unlimited host keeps reading every retained Finding,
    /// including rows registered before admission required a catalog registration.
    /// </remarks>
    private string[]? VisibleRepositories(CancellationToken cancellationToken) => catalog.Access.Workspaces?
        .SelectMany(workspace => catalog.ListRepositories(workspace, cancellationToken: cancellationToken))
        .Select(repository => repository.RepositoryId.ToString("D"))
        .Distinct(StringComparer.Ordinal)
        .ToArray();

    private static IQueryable<FindingRow> Visible(IQueryable<FindingRow> findings, string[]? repositories) =>
        repositories is null ? findings : findings.Where(finding => repositories.Contains(finding.RepositoryId));

    private static async Task<RetainedRegistration?> FindRegistrationAsync(ReviewsSession session, string operationKey, CancellationToken cancellationToken)
    {
        FindingRegistrationReceiptRow? receipt = await session.Db.Set<FindingRegistrationReceiptRow>()
            .SingleOrDefaultAsync(row => row.OperationKey == operationKey, cancellationToken);
        if (receipt is null)
        {
            return null;
        }

        FindingRow finding = await session.Findings.WithEvidence().SingleAsync(row => row.FindingId == receipt.FindingId, cancellationToken);
        return new RetainedRegistration(receipt.RequestFingerprint, ReviewRowMapper.ToFinding(finding));
    }

    private sealed class RegistrationTransaction(ReviewsWriteTransaction transaction, string operationKey, string repositoryId, RetainedRegistration? retained)
        : IFindingRegistrationTransaction
    {
        public RetainedRegistration? Retained => retained;

        public Task CommitAsync(DomainFinding finding, ReadOnlyMemory<byte> fingerprint, PullRequest? pullRequest, CancellationToken cancellationToken)
        {
            ArgumentNullException.ThrowIfNull(finding);
            return transaction.CompleteAsync(async session =>
            {
                PullRequestRow? observed = pullRequest is null ? null : await session.PullRequests.StageAsync(repositoryId, pullRequest, cancellationToken);
                await session.Findings.AddAsync(finding, repositoryId, observed?.PullRequestId, cancellationToken);
                session.Db.Add(new FindingRegistrationReceiptRow
                {
                    OperationKey = operationKey,
                    RequestFingerprint = fingerprint.ToArray(),
                    FindingId = finding.Id.Value,
                    CommittedUtcTicks = StoredInstant.Ticks(finding.CreatedAt),
                    CommittedOffsetMinutes = StoredInstant.OffsetMinutes(finding.CreatedAt)
                });
            }, UncertainRegistration, cancellationToken);
        }

        public ValueTask DisposeAsync() => transaction.DisposeAsync();
    }
}
