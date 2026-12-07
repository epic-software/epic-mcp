using Epic.Reviews.Contracts;
using Epic.Reviews.Contracts.PullRequests;
using Epic.Reviews.Data.Sql.RowMappers;
using Epic.Reviews.Data.Sql.Rows;
using Microsoft.EntityFrameworkCore;

namespace Epic.Reviews.Data.Sql.Stores;

/// <summary>
/// Loads and stages the publication attempts of Finding comments.
/// </summary>
/// <remarks>Bound to the context of one operation. Not safe for concurrent use.</remarks>
/// <param name="db">The operation-owned context.</param>
internal sealed class PublicationStore(ReviewsDbContext db)
{
    /// <summary>
    /// Reads the publication that is retained under an operation key.
    /// </summary>
    /// <param name="operationKey">The caller's replay identity.</param>
    /// <param name="cancellationToken">Cancels the read.</param>
    /// <returns>The retained publication, or null when the key is new.</returns>
    internal FindingCommentPublicationRow? Find(Guid operationKey, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        string key = PublicationRowMapper.ToKey(operationKey);
        return db.FindingCommentPublications.SingleOrDefault(publication => publication.OperationKey == key);
    }

    /// <summary>
    /// Reads every publication attempt of one Finding.
    /// </summary>
    /// <param name="findingId">The retained Finding identity.</param>
    /// <param name="cancellationToken">Cancels the read.</param>
    /// <returns>The attempts in no particular order. Empty when there are none.</returns>
    internal List<FindingCommentPublicationRow> ListForFinding(string findingId, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        return db.FindingCommentPublications.Where(publication => publication.FindingId == findingId).ToList();
    }

    /// <summary>
    /// Tells which of a set of Findings have a comment that the provider acknowledged.
    /// </summary>
    /// <param name="findingIds">The Finding identities of one inventory page.</param>
    /// <param name="cancellationToken">Cancels the read.</param>
    /// <returns>The identities with at least one posted comment.</returns>
    internal List<string> ListPostedFindingIds(string[] findingIds, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        return db.FindingCommentPublications
            .Where(publication => publication.Status == FindingCommentStatus.Posted && findingIds.Contains(publication.FindingId))
            .Select(publication => publication.FindingId)
            .Distinct()
            .ToList();
    }

    /// <summary>
    /// Retains the old destination for pending or rejected claims before a verified owner transfer.
    /// </summary>
    internal void PreserveClaimTargets(string pullRequestId, PullRequestLocatorDto target, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        var publications = db.FindingCommentPublications
            .Where(publication => publication.Status != FindingCommentStatus.Posted
                && db.Findings.Any(finding => finding.FindingId == publication.FindingId && finding.PullRequestId == pullRequestId))
            .ToList();
        foreach (FindingCommentPublicationRow row in publications)
        {
            cancellationToken.ThrowIfCancellationRequested();
            PublicationRowMapper.PreserveClaimTarget(row, target);
        }
    }

    /// <summary>
    /// Stages the first receipt of a claimed publication.
    /// </summary>
    /// <param name="receipt">The receipt of the claim.</param>
    /// <param name="fingerprint">The 32-byte fingerprint of the publication intent.</param>
    /// <param name="target">The claimed destination.</param>
    internal void Add(FindingCommentReceipt receipt, ReadOnlyMemory<byte> fingerprint, PullRequestLocatorDto target) =>
        db.FindingCommentPublications.Add(PublicationRowMapper.ToRow(receipt, fingerprint, target));
}
