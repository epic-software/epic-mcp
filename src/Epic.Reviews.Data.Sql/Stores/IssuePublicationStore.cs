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
    internal FindingIssuePublicationRow? Find(Guid operationKey, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        string key = IssuePublicationRowMapper.ToKey(operationKey);
        return db.FindingIssuePublications.SingleOrDefault(publication => publication.OperationKey == key);
    }

    /// <summary>
    /// Reads every attempt to open an issue for one Finding.
    /// </summary>
    /// <param name="findingId">The retained Finding identity.</param>
    /// <param name="cancellationToken">Cancels the read.</param>
    /// <returns>The attempts in no particular order. Empty when there are none.</returns>
    internal List<FindingIssuePublicationRow> ListForFinding(string findingId, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        return db.FindingIssuePublications.Where(publication => publication.FindingId == findingId).ToList();
    }

    /// <summary>
    /// Checks for an acknowledged issue or a claim whose outcome is still unknown.
    /// </summary>
    /// <param name="findingId">The retained Finding identity.</param>
    /// <param name="cancellationToken">Cancels the read.</param>
    /// <returns>True when another dispatch could duplicate an issue.</returns>
    internal bool HasActiveClaim(string findingId, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        return db.FindingIssuePublications
            .Any(publication => publication.FindingId == findingId && publication.Status != FindingIssueStatus.Rejected);
    }

    /// <summary>
    /// Stages the first receipt of a claimed issue.
    /// </summary>
    /// <param name="receipt">The receipt of the claim.</param>
    /// <param name="fingerprint">The 32-byte fingerprint of the intent to open the issue.</param>
    internal void Add(FindingIssueReceipt receipt, ReadOnlyMemory<byte> fingerprint) =>
        db.FindingIssuePublications.Add(IssuePublicationRowMapper.ToRow(receipt, fingerprint));
}
