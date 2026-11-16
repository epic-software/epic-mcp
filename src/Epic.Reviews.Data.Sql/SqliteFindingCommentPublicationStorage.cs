using Epic.Reviews.Contracts;
using Epic.Reviews.Domain;
using Epic.Reviews.Domain.Base;
using Epic.Reviews.Domain.PullRequests;
using Epic.Workspace.Contracts;
using Microsoft.EntityFrameworkCore;

namespace Epic.Reviews.Data.Sql;

/// <summary>
/// Retains comment publication attempts in SQLite.
/// </summary>
/// <remarks>
/// Dispatch ownership is committed before any network access, so a restart cannot replay a provider write
/// that was never acknowledged.
/// </remarks>
/// <param name="unitOfWork">Runs each operation with its own context and the shared failure policy.</param>
/// <param name="catalog">Resolves the repositories of the workspace the caller selected.</param>
public sealed class SqliteFindingCommentPublicationStorage(ReviewsUnitOfWork unitOfWork, IWorkspaceCatalogQueryService catalog)
    : IFindingCommentPublicationStorage
{
    private const string ClaimedMessage = "Posting may still be in progress or may have completed. Check the pull request before posting another comment.";
    private const string UncertainClaim = "The comment claim outcome is uncertain. Check the pull request before posting again with the same operation key.";

    /// <inheritdoc />
    public Task<FindingPublicationTarget?> FindTargetAsync(Guid workspaceId, FindingId findingId, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(findingId);
        return unitOfWork.ReadAsync(async session =>
        {
            string[] repositories = catalog.ListRepositories(workspaceId, cancellationToken: cancellationToken)
                .Select(checkout => checkout.RepositoryId.ToString("D")).ToArray();
            string id = findingId.Value;
            FindingRow? row = await session.Db.Set<FindingRow>()
                .Include(finding => finding.InitialRevision)
                .Include(finding => finding.CurrentRevision)
                .SingleOrDefaultAsync(finding => finding.FindingId == id && repositories.Contains(finding.RepositoryId), cancellationToken);
            if (row is null)
            {
                return null;
            }

            PullRequestRow? observed = row.PullRequestId is null
                ? null
                : await session.Db.Set<PullRequestRow>().SingleAsync(pullRequest => pullRequest.PullRequestId == row.PullRequestId, cancellationToken);
            return Target(row, observed);
        }, cancellationToken);
    }

    /// <inheritdoc />
    public Task<FindingCommentClaim> ClaimAsync(PostFindingComment command, ReadOnlyMemory<byte> fingerprint, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(command);
        return unitOfWork.WriteAsync(async session =>
        {
            string key = OperationKey(command.OperationKey);
            FindingCommentPublicationRow? row = await session.Db.Set<FindingCommentPublicationRow>()
                .SingleOrDefaultAsync(publication => publication.OperationKey == key, cancellationToken);
            if (row is not null)
            {
                if (!row.RequestFingerprint.AsSpan().SequenceEqual(fingerprint.Span))
                {
                    throw new ReviewConflictException("The comment operation key already belongs to different content or placement.");
                }

                FindingCommentReceipt retained = StoredDocuments.Read<FindingCommentReceipt>(row.ReceiptJson);
                if (retained.Status != FindingCommentStatus.Rejected)
                {
                    return new FindingCommentClaim(false, retained);
                }
            }

            var receipt = new FindingCommentReceipt(command.OperationKey, command.FindingId, command.RevisionId, command.Body,
                command.Placement, FindingCommentStatus.Uncertain, Comment: null, ClaimedMessage, PostedAt: null);
            if (row is null)
            {
                session.Db.Add(new FindingCommentPublicationRow
                {
                    OperationKey = key,
                    FindingId = command.FindingId,
                    RequestFingerprint = fingerprint.ToArray(),
                    Status = receipt.Status,
                    ReceiptJson = StoredDocuments.Write(receipt)
                });
            }
            else
            {
                Write(row, receipt);
            }

            return new FindingCommentClaim(true, receipt);
        }, UncertainClaim, cancellationToken);
    }

    /// <inheritdoc />
    public Task<FindingCommentReceipt> CompleteAsync(FindingCommentReceipt receipt, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(receipt);
        return unitOfWork.SaveAsync(async session =>
        {
            string key = OperationKey(receipt.OperationKey);
            FindingCommentPublicationRow row = await session.Db.Set<FindingCommentPublicationRow>()
                .SingleOrDefaultAsync(publication => publication.OperationKey == key, cancellationToken)
                ?? throw new InvalidDataException("The comment publication claim is missing.");
            if (row.Status == FindingCommentStatus.Posted)
            {
                return StoredDocuments.Read<FindingCommentReceipt>(row.ReceiptJson);
            }

            Write(row, receipt);
            return receipt;
        }, cancellationToken);
    }

    /// <summary>
    /// Reads a retained publication receipt.
    /// </summary>
    /// <param name="row">The stored publication.</param>
    /// <returns>The receipt as it was last written.</returns>
    /// <exception cref="InvalidDataException">The stored receipt breaks a rule of its type.</exception>
    internal static FindingCommentReceipt Receipt(FindingCommentPublicationRow row) => StoredDocuments.Read<FindingCommentReceipt>(row.ReceiptJson);

    private static string OperationKey(Guid operationKey) => operationKey.ToString("D");

    private static void Write(FindingCommentPublicationRow row, FindingCommentReceipt receipt)
    {
        row.Status = receipt.Status;
        row.ReceiptJson = StoredDocuments.Write(receipt);
    }

    private static FindingPublicationTarget Target(FindingRow row, PullRequestRow? observed)
    {
        if (!Guid.TryParseExact(row.RepositoryId, "D", out Guid repositoryId))
        {
            throw new InvalidDataException("Stored Finding names an invalid repository.");
        }

        ContentRevisionRow initialRow = row.InitialRevision ?? throw new InvalidDataException("Stored Finding has no initial revision.");
        ContentRevisionRow currentRow = row.CurrentRevision ?? throw new InvalidDataException("Stored Finding has no current revision.");
        ConcernContentRevision initial = ReviewRowMapper.ToRevision(initialRow);
        ConcernContentRevision current = row.CurrentRevisionId == row.InitialRevisionId ? initial : ReviewRowMapper.ToRevision(currentRow);
        PullRequestIdentity? pullRequest = observed is null ? null : ReviewRowMapper.ToPullRequest(observed).Identity;
        return new FindingPublicationTarget(repositoryId, initial, current, pullRequest);
    }
}
