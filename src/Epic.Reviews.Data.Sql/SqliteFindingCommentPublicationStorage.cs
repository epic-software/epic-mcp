using Epic.Reviews.Contracts;
using Epic.Reviews.Data.Sql.RowMappers;
using Epic.Reviews.Data.Sql.Rows;
using Epic.Reviews.Data.Sql.StoredFormats;
using Epic.Reviews.Domain;
using Epic.Reviews.Domain.Base;
using Epic.Workspace.Contracts;
using Microsoft.EntityFrameworkCore;

namespace Epic.Reviews.Data.Sql;

/// <summary>
/// Retains comment publication attempts in SQLite.
/// </summary>
/// <remarks>
/// Dispatch ownership is committed before any network access, so a restart cannot replay a provider write
/// that was never acknowledged. Both writes hold the SQLite writer lock from their first read, so a claim and a
/// completion of the same operation key never decide on stale state.
/// </remarks>
/// <param name="unitOfWork">Runs each operation with its own context and the shared failure policy.</param>
/// <param name="catalog">Resolves the repositories of the workspace the caller selected.</param>
public sealed class SqliteFindingCommentPublicationStorage(ReviewsUnitOfWork unitOfWork, IWorkspaceCatalogQueryService catalog)
    : IFindingCommentPublicationStorage
{
    private const string ClaimedMessage = "Posting may still be in progress or may have completed. Check the pull request before posting another comment.";
    private const string UncertainClaim = "The comment claim outcome is uncertain. Check the pull request before posting again with the same operation key.";
    private const string UncertainCompletion = "The comment outcome may not have been recorded. Check the pull request before posting again with the same operation key.";

    /// <inheritdoc />
    public Task<FindingPublicationTarget?> FindTargetAsync(Guid workspaceId, FindingId findingId, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(findingId);
        return unitOfWork.ReadAsync(
            async db =>
            {
                string[] repositories = catalog.ListStoredRepositoryIds(workspaceId, cancellationToken);
                FindingRow? row = await db.FindingStore
                    .FindWithRevisionsAsync(findingId.Value, repositories, cancellationToken)
                    .ConfigureAwait(false);
                if (row is null)
                {
                    return null;
                }

                PullRequestRow? observed = await db.PullRequestStore.FindLinkedAsync(row.PullRequestId, cancellationToken).ConfigureAwait(false);
                (ConcernContentRevision initial, ConcernContentRevision current) = FindingRowMapper.ToRevisions(row);
                return new FindingPublicationTarget(
                    StoredRepositoryId.Read(row.RepositoryId),
                    initial,
                    current,
                    observed is null ? null : PullRequestRowMapper.ToPullRequest(observed).Identity);
            },
            cancellationToken);
    }

    /// <inheritdoc />
    public async Task<FindingCommentClaim> ClaimAsync(PostFindingComment command, ReadOnlyMemory<byte> fingerprint, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(command);
        await using ReviewsDbContext db = await unitOfWork.BeginWriteAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            FindingCommentPublicationRow? row = await db.PublicationStore.FindAsync(command.OperationKey, cancellationToken).ConfigureAwait(false);
            if (row is not null)
            {
                if (!row.RequestFingerprint.AsSpan().SequenceEqual(fingerprint.Span))
                {
                    throw new ReviewConflictException("The comment operation key already belongs to different content or placement.");
                }

                FindingCommentReceipt retained = PublicationRowMapper.ToReceipt(row);
                if (retained.Status != FindingCommentStatus.Rejected)
                {
                    await ReviewsUnitOfWork.SaveAndCommitAsync(db, UncertainClaim, cancellationToken).ConfigureAwait(false);
                    return new FindingCommentClaim(false, retained);
                }
            }

            var receipt = new FindingCommentReceipt(
                command.OperationKey,
                command.FindingId,
                command.RevisionId,
                command.Body,
                command.Placement,
                FindingCommentStatus.Uncertain,
                Comment: null,
                ClaimedMessage,
                PostedAt: null);
            if (row is null)
            {
                db.PublicationStore.Add(receipt, fingerprint);
            }
            else
            {
                PublicationRowMapper.Apply(receipt, row);
            }

            await ReviewsUnitOfWork.SaveAndCommitAsync(db, UncertainClaim, cancellationToken).ConfigureAwait(false);
            return new FindingCommentClaim(true, receipt);
        }
        catch (Exception error) when (ReviewStorageFailures.Translate(error) is { } translated)
        {
            throw translated;
        }
    }

    /// <inheritdoc />
    public async Task<FindingCommentReceipt> CompleteAsync(FindingCommentReceipt receipt, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(receipt);
        await using ReviewsDbContext db = await unitOfWork.BeginWriteAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            FindingCommentPublicationRow row = await db.PublicationStore.FindAsync(receipt.OperationKey, cancellationToken).ConfigureAwait(false)
                ?? throw new InvalidDataException("The comment publication claim is missing.");
            if (row.Status == FindingCommentStatus.Posted)
            {
                // A posted receipt is final. A late or repeated completion must not replace it.
                FindingCommentReceipt retained = PublicationRowMapper.ToReceipt(row);
                await ReviewsUnitOfWork.SaveAndCommitAsync(db, UncertainCompletion, cancellationToken).ConfigureAwait(false);
                return retained;
            }

            PublicationRowMapper.Apply(receipt, row);
            await ReviewsUnitOfWork.SaveAndCommitAsync(db, UncertainCompletion, cancellationToken).ConfigureAwait(false);
            return receipt;
        }
        catch (Exception error) when (ReviewStorageFailures.Translate(error) is { } translated)
        {
            throw translated;
        }
    }
}
