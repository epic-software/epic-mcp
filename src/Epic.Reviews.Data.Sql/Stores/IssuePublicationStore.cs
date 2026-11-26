using Epic.Reviews.Contracts;
using Epic.Reviews.Data.Sql.RowMappers;
using Epic.Reviews.Data.Sql.Rows;
using Microsoft.EntityFrameworkCore;

namespace Epic.Reviews.Data.Sql.Stores;

/// <summary>
/// Loads and stages the attempts to open an issue for a Finding.
/// </summary>
/// <remarks>Bound to the context of one operation. Not safe for concurrent use.</remarks>
/// <param name="db">The operation-owned context.</param>
internal sealed class IssuePublicationStore(ReviewsDbContext db)
{
    /// <summary>
    /// Reads the attempt that is retained under an operation key.
    /// </summary>
    /// <param name="operationKey">The caller's replay identity.</param>
    /// <param name="cancellationToken">Cancels the read.</param>
    /// <returns>The retained attempt, or null when the key is new.</returns>
    internal Task<FindingIssuePublicationRow?> FindAsync(Guid operationKey, CancellationToken cancellationToken)
    {
        string key = IssuePublicationRowMapper.ToKey(operationKey);
        return db.FindingIssuePublications.SingleOrDefaultAsync(publication => publication.OperationKey == key, cancellationToken);
    }

    /// <summary>
    /// Reads every attempt to open an issue for one Finding.
    /// </summary>
    /// <param name="findingId">The retained Finding identity.</param>
    /// <param name="cancellationToken">Cancels the read.</param>
    /// <returns>The attempts in no particular order. Empty when there are none.</returns>
    internal Task<List<FindingIssuePublicationRow>> ListForFindingAsync(string findingId, CancellationToken cancellationToken) =>
        db.FindingIssuePublications.Where(publication => publication.FindingId == findingId).ToListAsync(cancellationToken);

    /// <summary>
    /// Checks for an acknowledged issue or a claim whose outcome is still unknown.
    /// </summary>
    /// <param name="findingId">The retained Finding identity.</param>
    /// <param name="cancellationToken">Cancels the read.</param>
    /// <returns>True when another dispatch could duplicate an issue.</returns>
    internal Task<bool> HasActiveClaimAsync(string findingId, CancellationToken cancellationToken) => db.FindingIssuePublications
        .AnyAsync(publication => publication.FindingId == findingId && publication.Status != FindingIssueStatus.Rejected, cancellationToken);

    /// <summary>
    /// Stages the first receipt of a claimed issue.
    /// </summary>
    /// <param name="receipt">The receipt of the claim.</param>
    /// <param name="fingerprint">The 32-byte fingerprint of the intent to open the issue.</param>
    internal void Add(FindingIssueReceipt receipt, ReadOnlyMemory<byte> fingerprint) =>
        db.FindingIssuePublications.Add(IssuePublicationRowMapper.ToRow(receipt, fingerprint));
}
