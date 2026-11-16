using Epic.Reviews.Contracts;
using Epic.Reviews.Data.Sql.Projections;
using Epic.Reviews.Data.Sql.RowMappers;
using Epic.Reviews.Data.Sql.Rows;
using Epic.Reviews.Data.Sql.StoredFormats;
using Epic.Reviews.Domain.Base;
using Microsoft.EntityFrameworkCore;
using DomainFinding = Epic.Reviews.Domain.Finding;

namespace Epic.Reviews.Data.Sql.Stores;

/// <summary>
/// Loads Findings with what their aggregate needs, lists them, and stages new and revised ones.
/// </summary>
/// <remarks>
/// Where a method takes a set of repositories, null means that the host is not limited and every repository is
/// in scope. Bound to the context of one operation. Not safe for concurrent use.
/// </remarks>
/// <param name="db">The operation-owned context.</param>
/// <param name="revisions">Admits the evidence of a new or revised Finding.</param>
internal sealed class FindingStore(ReviewsDbContext db, RevisionStore revisions)
{
    /// <summary>
    /// Finds one Finding with both pinned revisions and its notes.
    /// </summary>
    /// <param name="findingId">The retained Finding identity.</param>
    /// <param name="repositories">The stored identities of the repositories in scope, or null for every repository.</param>
    /// <param name="cancellationToken">Cancels the read.</param>
    /// <returns>A row that can be mapped to the aggregate, or null when no Finding in scope has this identity.</returns>
    internal Task<FindingRow?> FindAsync(string findingId, string[]? repositories, CancellationToken cancellationToken) =>
        InScope(WithRevisions().Include(finding => finding.Notes), repositories)
            .SingleOrDefaultAsync(finding => finding.FindingId == findingId, cancellationToken);

    /// <summary>
    /// Finds one Finding with both pinned revisions, without its notes.
    /// </summary>
    /// <param name="findingId">The retained Finding identity.</param>
    /// <param name="repositories">The stored identities of the repositories in scope, or null for every repository.</param>
    /// <param name="cancellationToken">Cancels the read.</param>
    /// <returns>A row that can be mapped to its revisions, or null when no Finding in scope has this identity.</returns>
    internal Task<FindingRow?> FindWithRevisionsAsync(string findingId, string[]? repositories, CancellationToken cancellationToken) =>
        InScope(WithRevisions(), repositories)
            .SingleOrDefaultAsync(finding => finding.FindingId == findingId, cancellationToken);

    /// <summary>
    /// Finds the Finding that holds a display number.
    /// </summary>
    /// <param name="number">The number of a display identity such as FND-0001.</param>
    /// <param name="cancellationToken">Cancels the read.</param>
    /// <returns>The retained Finding identity, or null when the number was never assigned.</returns>
    internal Task<string?> FindIdByDisplayNumberAsync(long number, CancellationToken cancellationToken) => db.FindingDisplayNumbers
        .Where(display => display.Number == number)
        .Select(display => display.FindingId)
        .SingleOrDefaultAsync(cancellationToken);

    /// <summary>
    /// Finds the key of the registration that created a Finding.
    /// </summary>
    /// <param name="findingId">The retained Finding identity.</param>
    /// <param name="cancellationToken">Cancels the read.</param>
    /// <returns>The operation key, or null when the Finding came from an accepted Flag.</returns>
    internal Task<string?> FindOperationKeyAsync(string findingId, CancellationToken cancellationToken) => db.FindingRegistrationReceipts
        .Where(receipt => receipt.FindingId == findingId)
        .Select(receipt => receipt.OperationKey)
        .SingleOrDefaultAsync(cancellationToken);

    /// <summary>
    /// Lists the most recent Findings by the title and description of their current revision.
    /// </summary>
    /// <param name="term">The text to look for in title and description, without regard to case. Empty lists everything.</param>
    /// <param name="repositories">The stored identities of the repositories in scope, or null for every repository.</param>
    /// <param name="limit">The largest number of rows to return.</param>
    /// <param name="cancellationToken">Cancels the query.</param>
    /// <returns>The newest Findings first, then by identity. No evidence is loaded.</returns>
    internal Task<List<FindingListingRow>> ListAsync(string term, string[]? repositories, int limit, CancellationToken cancellationToken)
    {
        IQueryable<FindingRow> findings = InScope(db.Findings, repositories);
        if (term.Length != 0)
        {
            findings = findings.Where(finding => ReviewTextSearch.Contains(finding.CurrentRevision!.Title, term)
                || ReviewTextSearch.Contains(finding.CurrentRevision!.ShortDescription, term));
        }

        IQueryable<FindingListingRow> listings =
            from finding in findings
            join receipt in db.FindingRegistrationReceipts on finding.FindingId equals receipt.FindingId into receipts
            from receipt in receipts.DefaultIfEmpty()
            orderby finding.CreatedUtcTicks descending, finding.FindingId
            select new FindingListingRow
            {
                FindingId = finding.FindingId,
                Title = finding.CurrentRevision!.Title,
                ShortDescription = finding.CurrentRevision!.ShortDescription,
                CreatedUtcTicks = finding.CreatedUtcTicks,
                CreatedOffsetMinutes = finding.CreatedOffsetMinutes,
                OperationKey = receipt == null ? null : receipt.OperationKey
            };
        return listings.Take(limit).ToListAsync(cancellationToken);
    }

    /// <summary>
    /// Reads the registration that is retained under an operation key.
    /// </summary>
    /// <param name="operationKey">The caller's replay identity.</param>
    /// <param name="cancellationToken">Cancels the read.</param>
    /// <returns>The replay receipt and the Finding it established, or null when the key is new.</returns>
    internal async Task<(FindingRegistrationReceiptRow Receipt, FindingRow Finding)?> FindRegistrationAsync(
        string operationKey,
        CancellationToken cancellationToken)
    {
        FindingRegistrationReceiptRow? receipt = await db.FindingRegistrationReceipts
            .SingleOrDefaultAsync(row => row.OperationKey == operationKey, cancellationToken)
            .ConfigureAwait(false);
        if (receipt is null)
        {
            return null;
        }

        FindingRow finding = await WithRevisions()
            .Include(row => row.Notes)
            .SingleAsync(row => row.FindingId == receipt.FindingId, cancellationToken)
            .ConfigureAwait(false);
        return (receipt, finding);
    }

    /// <summary>
    /// Stages a Finding with its evidence, its notes and the request for a display number.
    /// </summary>
    /// <param name="finding">The aggregate to retain.</param>
    /// <param name="repositoryId">The stored identity of the catalog repository that owns it.</param>
    /// <param name="pullRequestId">The retained pull request row to link, or null.</param>
    /// <param name="cancellationToken">Cancels the revision lookups.</param>
    /// <returns>Completion after everything is staged. Nothing is saved.</returns>
    /// <exception cref="ReviewConflictException">A revision identity already belongs to different evidence.</exception>
    internal async Task AddAsync(DomainFinding finding, string repositoryId, string? pullRequestId, CancellationToken cancellationToken)
    {
        ContentRevisionRow initial = await revisions
            .AdmitAsync(repositoryId, finding.InitialContentRevision, cancellationToken)
            .ConfigureAwait(false);
        ContentRevisionRow current = finding.CurrentContentRevisionId == finding.InitialContentRevisionId
            ? initial
            : await revisions.AdmitAsync(repositoryId, finding.CurrentContentRevision, cancellationToken).ConfigureAwait(false);
        FindingRow row = FindingRowMapper.ToRow(finding, repositoryId, pullRequestId);
        row.InitialRevision = initial;
        row.CurrentRevision = current;
        db.Findings.Add(row);
        db.FindingDisplayNumbers.Add(new FindingDisplayNumberRow { FindingId = row.FindingId });
    }

    /// <summary>
    /// Stages the replay receipt of a registration.
    /// </summary>
    /// <param name="operationKey">The caller's replay identity.</param>
    /// <param name="fingerprint">The 32-byte fingerprint of the request.</param>
    /// <param name="finding">The Finding the registration established.</param>
    internal void AddReceipt(string operationKey, ReadOnlyMemory<byte> fingerprint, DomainFinding finding) =>
        db.FindingRegistrationReceipts.Add(new FindingRegistrationReceiptRow
        {
            OperationKey = operationKey,
            RequestFingerprint = fingerprint.ToArray(),
            FindingId = finding.Id.Value,
            CommittedUtcTicks = StoredInstant.Ticks(finding.CreatedAt),
            CommittedOffsetMinutes = StoredInstant.OffsetMinutes(finding.CreatedAt)
        });

    /// <summary>
    /// Points a Finding at newer evidence and states the row version that was read.
    /// </summary>
    /// <param name="row">The tracked row of the Finding.</param>
    /// <param name="revision">The newer evidence in the same repository.</param>
    /// <param name="updatedAt">The transition time.</param>
    /// <param name="cancellationToken">Cancels the revision lookup.</param>
    /// <returns>Completion after the change is staged. The save fails for a writer that read an older version.</returns>
    /// <exception cref="ReviewConflictException">The revision identity already belongs to different evidence.</exception>
    internal async Task ReviseAsync(FindingRow row, ConcernContentRevision revision, DateTimeOffset updatedAt, CancellationToken cancellationToken)
    {
        ContentRevisionRow current = await revisions.AdmitAsync(row.RepositoryId, revision, cancellationToken).ConfigureAwait(false);
        row.CurrentRevision = current;
        row.CurrentRevisionId = current.RevisionId;
        row.UpdatedUtcTicks = StoredInstant.Ticks(updatedAt);
        row.UpdatedOffsetMinutes = StoredInstant.OffsetMinutes(updatedAt);
        // The version is the concurrency token: the update only matches the version this operation read.
        row.Version = checked(row.Version + 1);
    }

    private IQueryable<FindingRow> WithRevisions() => db.Findings
        .Include(finding => finding.InitialRevision)
        .Include(finding => finding.CurrentRevision);

    private static IQueryable<FindingRow> InScope(IQueryable<FindingRow> findings, string[]? repositories) =>
        repositories is null ? findings : findings.Where(finding => repositories.Contains(finding.RepositoryId));
}
