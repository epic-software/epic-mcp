using Epic.Reviews.Contracts;
using Epic.Reviews.Domain.Base;
using Microsoft.EntityFrameworkCore;
using DomainFinding = Epic.Reviews.Domain.Finding;

namespace Epic.Reviews.Data.Sql;

/// <summary>
/// Loads Findings with what their aggregate needs and stages new ones.
/// </summary>
/// <remarks>Bound to the context of one operation. Not safe for concurrent use.</remarks>
/// <param name="db">The operation-owned context.</param>
/// <param name="revisions">Admits the evidence of a new Finding.</param>
internal sealed class FindingStore(ReviewsDbContext db, RevisionStore revisions)
{
    /// <summary>
    /// Queries Findings together with both pinned revisions.
    /// </summary>
    /// <returns>A composable query whose rows can be mapped to revisions.</returns>
    internal IQueryable<FindingRow> WithRevisions() => db.Findings
        .Include(finding => finding.InitialRevision)
        .Include(finding => finding.CurrentRevision);

    /// <summary>
    /// Queries Findings together with both pinned revisions and their notes.
    /// </summary>
    /// <returns>A composable query whose rows can be mapped to aggregates.</returns>
    internal IQueryable<FindingRow> WithEvidence() => WithRevisions().Include(finding => finding.Notes);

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

        FindingRow finding = await WithEvidence()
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
}
