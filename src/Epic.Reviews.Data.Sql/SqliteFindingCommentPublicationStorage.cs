using Epic.Reviews.Contracts;
using Epic.Reviews.Contracts.PullRequests;
using Epic.Reviews.Data.Sql.RowMappers;
using Epic.Reviews.Data.Sql.Rows;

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
/// <param name="policy">Decides whether retained work can be replayed or dispatched again.</param>
public sealed class SqliteFindingCommentPublicationStorage(ReviewsUnitOfWork unitOfWork, PublicationPolicy policy) : IFindingCommentPublicationStorage
{
    private const string ClaimedMessage = "Posting may still be in progress or may have completed. Check the pull request before posting another comment.";
    private const string UncertainClaim = "The comment claim outcome is uncertain. Check the pull request before posting again with the same operation key.";
    private const string UncertainCompletion = "The comment outcome may not have been recorded. Check the pull request before posting again with the same operation key.";

    /// <inheritdoc />
    public Task<FindingCommentReceipt?> FindReplayAsync(PostFindingComment command, PullRequestLocatorDto target,
        CancellationToken cancellationToken, PullRequestLocatorDto? observedTarget = null)
    {
        ArgumentNullException.ThrowIfNull(command);
        return unitOfWork.ReadAsync<FindingCommentReceipt?>(db =>
        {
            FindingCommentPublicationRow? row = db.PublicationStore.Find(command.OperationKey, cancellationToken);
            return Replay(row, command, target, observedTarget);
        }, cancellationToken);
    }

    /// <inheritdoc />
    public Task<FindingCommentClaim> ClaimAsync(PostFindingComment command, PullRequestLocatorDto target, CancellationToken cancellationToken,
        PullRequestLocatorDto? observedTarget = null)
    {
        ArgumentNullException.ThrowIfNull(command);
        byte[] fingerprint = RegistrationFingerprint.ForComment(command, target);
        return unitOfWork.WriteAsync<FindingCommentClaim>(db =>
        {
            FindingCommentPublicationRow? row = db.PublicationStore.Find(command.OperationKey, cancellationToken);
            if (Replay(row, command, target, observedTarget) is { } retained)
            {
                return new(new FindingCommentClaim(false, retained), HasWrite: false);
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
                db.PublicationStore.Add(receipt, fingerprint, target);
            }
            else
            {
                row.RequestFingerprint = fingerprint;
                PublicationRowMapper.Apply(receipt, row, target);
            }

            return new(new FindingCommentClaim(true, receipt), HasWrite: true);
        }, UncertainClaim, cancellationToken);
    }

    private FindingCommentReceipt? Replay(FindingCommentPublicationRow? row, PostFindingComment command,
        PullRequestLocatorDto target, PullRequestLocatorDto? observedTarget) =>
        row is null ? null : policy.ReplayComment(command, target, PublicationRowMapper.ToReceipt(row), row.RequestFingerprint,
            PublicationRowMapper.ClaimTarget(row), observedTarget);

    /// <inheritdoc />
    public Task<FindingCommentReceipt> CompleteAsync(FindingCommentReceipt receipt, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(receipt);
        return unitOfWork.WriteAsync<FindingCommentReceipt>(db =>
        {
            FindingCommentPublicationRow row = db.PublicationStore.Find(receipt.OperationKey, cancellationToken)
                ?? throw new InvalidDataException("The comment publication claim is missing.");
            if (PublicationPolicy.IsFinal(row.Status))
            {
                // A posted receipt is final. A late or repeated completion must not replace it.
                FindingCommentReceipt retained = PublicationRowMapper.ToReceipt(row);
                return new(retained, HasWrite: false);
            }

            PullRequestLocatorDto? target = receipt.Comment is null ? PublicationRowMapper.ClaimTarget(row) : null;
            PublicationRowMapper.Apply(receipt, row, target);
            return new(receipt, HasWrite: true);
        }, UncertainCompletion, cancellationToken);
    }
}
