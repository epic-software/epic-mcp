using Epic.Reviews.Contracts;
using Epic.Reviews.Data.Sql.RowMappers;
using Epic.Reviews.Data.Sql.Rows;

namespace Epic.Reviews.Data.Sql;

/// <summary>
/// Retains the attempts to open an issue in SQLite.
/// </summary>
/// <remarks>
/// Dispatch ownership is committed before any network access, so a restart cannot replay a provider write
/// that was never acknowledged. Both writes hold the SQLite writer lock from their first read. A Finding with
/// an opened issue admits no claim under another key. Two attempts under different keys that are in flight at
/// the same moment can both reach the provider; the unique index then keeps the store at one opened issue and
/// the second outcome is reported as a storage failure.
/// </remarks>
/// <param name="unitOfWork">Runs each operation with its own context and the shared failure policy.</param>
public sealed class SqliteFindingIssuePublicationStorage(ReviewsUnitOfWork unitOfWork) : IFindingIssuePublicationStorage
{
    private const string ClaimedMessage = "Opening the issue may still be in progress or may have completed. Check the repository before opening another issue.";
    private const string UncertainClaim = "The issue claim outcome is uncertain. Check the repository before trying again with the same operation key.";
    private const string UncertainCompletion = "The issue outcome may not have been recorded. Check the repository before trying again with the same operation key.";

    /// <inheritdoc />
    public Task<FindingIssueClaim> ClaimAsync(OpenFindingIssue command, ReadOnlyMemory<byte> fingerprint, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(command);
        return unitOfWork.WriteAsync(
            async session =>
            {
                FindingIssuePublicationRow? row = await session.IssuePublications.FindAsync(command.OperationKey, cancellationToken).ConfigureAwait(false);
                if (row is not null)
                {
                    if (!row.RequestFingerprint.AsSpan().SequenceEqual(fingerprint.Span))
                    {
                        throw new ReviewConflictException("The issue operation key already belongs to a different issue.");
                    }

                    FindingIssueReceipt retained = IssuePublicationRowMapper.ToReceipt(row);
                    if (retained.Status != FindingIssueStatus.Rejected)
                    {
                        return new FindingIssueClaim(false, retained);
                    }
                }

                if (await session.IssuePublications.HasOpenedAsync(command.FindingId, cancellationToken).ConfigureAwait(false))
                {
                    throw new ReviewConflictException("This Finding already has an issue. Refresh the Finding.");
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
                    OpenedAt: null);
                if (row is null)
                {
                    session.IssuePublications.Add(receipt, fingerprint);
                }
                else
                {
                    IssuePublicationRowMapper.Apply(receipt, row);
                }

                return new FindingIssueClaim(true, receipt);
            },
            UncertainClaim,
            cancellationToken);
    }

    /// <inheritdoc />
    public Task<FindingIssueReceipt> CompleteAsync(FindingIssueReceipt receipt, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(receipt);
        return unitOfWork.WriteAsync(
            async session =>
            {
                FindingIssuePublicationRow row = await session.IssuePublications.FindAsync(receipt.OperationKey, cancellationToken).ConfigureAwait(false)
                    ?? throw new InvalidDataException("The issue publication claim is missing.");
                if (row.Status == FindingIssueStatus.Opened)
                {
                    // An opened receipt is final. A late or repeated completion must not replace it.
                    return IssuePublicationRowMapper.ToReceipt(row);
                }

                IssuePublicationRowMapper.Apply(receipt, row);
                return receipt;
            },
            UncertainCompletion,
            cancellationToken);
    }
}
