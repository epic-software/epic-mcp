using Epic.Reviews.Contracts;
using Epic.Reviews.Data.Sql.RowMappers;
using Epic.Reviews.Data.Sql.Rows;

namespace Epic.Reviews.Data.Sql;

/// <summary>
/// Retains the attempts to open an issue in SQLite.
/// </summary>
/// <remarks>
/// Dispatch ownership is committed before any network access, so a restart cannot replay a provider write
/// that was never acknowledged. Both writes hold the SQLite writer lock from their first read. An uncertain claim reserves the Finding until its outcome is known. A definitive refusal releases it.
/// </remarks>
/// <param name="unitOfWork">Runs each operation with its own context and the shared failure policy.</param>
public sealed class SqliteFindingIssuePublicationStorage(ReviewsUnitOfWork unitOfWork) : IFindingIssuePublicationStorage
{
    private const string ClaimedMessage = "Opening the issue may still be in progress or may have completed. Check the repository before opening another issue.";
    private const string UncertainClaim = "The issue claim outcome is uncertain. Check the repository before trying again with the same operation key.";
    private const string UncertainCompletion = "The issue outcome may not have been recorded. Check the repository before trying again with the same operation key.";

    /// <inheritdoc />
    public Task<FindingIssueReceipt?> FindReplayAsync(Guid operationKey, ReadOnlyMemory<byte> fingerprint, CancellationToken cancellationToken) =>
        unitOfWork.ReadAsync(
            async db =>
            {
                FindingIssuePublicationRow? row = await db.IssuePublicationStore.FindAsync(operationKey, cancellationToken).ConfigureAwait(false);
                return FindReplay(row, fingerprint);
            },
            cancellationToken);

    /// <inheritdoc />
    public async Task<FindingIssueClaim> ClaimAsync(OpenFindingIssue command, ReadOnlyMemory<byte> fingerprint, CancellationToken cancellationToken, Uri? repositoryUrl = null)
    {
        ArgumentNullException.ThrowIfNull(command);
        await using ReviewsDbContext db = await unitOfWork.BeginWriteAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            FindingIssuePublicationRow? row = await db.IssuePublicationStore.FindAsync(command.OperationKey, cancellationToken).ConfigureAwait(false);
            if (FindReplay(row, fingerprint) is { } retained)
            {
                return new FindingIssueClaim(false, retained);
            }

            if (await db.IssuePublicationStore.HasActiveClaimAsync(command.FindingId, cancellationToken).ConfigureAwait(false))
            {
                throw new ReviewConflictException("This Finding already has an issue or an unresolved publication attempt. Check the Finding and repository.");
            }

            var receipt = new FindingIssueReceipt(
                command.OperationKey,
                command.FindingId,
                command.RevisionId,
                command.Title,
                command.Body,
                command.ConfirmedVisibility,
                FindingIssueStatus.Uncertain,
                Issue: null,
                ClaimedMessage,
                OpenedAt: null,
                RepositoryUrl: repositoryUrl);
            if (row is null)
            {
                db.IssuePublicationStore.Add(receipt, fingerprint);
            }
            else
            {
                IssuePublicationRowMapper.Apply(receipt, row);
            }

            await ReviewsUnitOfWork.SaveAndCommitAsync(db, UncertainClaim, cancellationToken).ConfigureAwait(false);
            return new FindingIssueClaim(true, receipt);
        }
        catch (Exception error) when (ReviewStorageFailures.Translate(error) is { } translated)
        {
            throw translated;
        }
    }

    /// <inheritdoc />
    public async Task<FindingIssueReceipt> CompleteAsync(FindingIssueReceipt receipt, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(receipt);
        await using ReviewsDbContext db = await unitOfWork.BeginWriteAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            FindingIssuePublicationRow row = await db.IssuePublicationStore.FindAsync(receipt.OperationKey, cancellationToken).ConfigureAwait(false)
                ?? throw new InvalidDataException("The issue publication claim is missing.");
            if (row.Status == FindingIssueStatus.Opened)
            {
                // An opened receipt is final. A late or repeated completion must not replace it.
                return IssuePublicationRowMapper.ToReceipt(row);
            }

            IssuePublicationRowMapper.Apply(receipt, row);
            await ReviewsUnitOfWork.SaveAndCommitAsync(db, UncertainCompletion, cancellationToken).ConfigureAwait(false);
            return receipt;
        }
        catch (Exception error) when (ReviewStorageFailures.Translate(error) is { } translated)
        {
            throw translated;
        }
    }

    private static FindingIssueReceipt? FindReplay(FindingIssuePublicationRow? row, ReadOnlyMemory<byte> fingerprint)
    {
        if (row is null)
        {
            return null;
        }

        if (!row.RequestFingerprint.AsSpan().SequenceEqual(fingerprint.Span))
        {
            throw new ReviewConflictException("The issue operation key already belongs to a different issue.");
        }

        FindingIssueReceipt retained = IssuePublicationRowMapper.ToReceipt(row);
        return retained.Status == FindingIssueStatus.Rejected ? null : retained;
    }
}
