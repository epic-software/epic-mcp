using Epic.Reviews.Contracts;
using Epic.Reviews.Contracts.PullRequests;
using Epic.Reviews.Data.Sql.RowMappers;
using Epic.Reviews.Data.Sql.Rows;
using Epic.Workspace.Contracts;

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
/// <param name="assignments">Supplies the configured review assignment authority.</param>
public sealed class SqliteFindingCommentPublicationStorage(ReviewsUnitOfWork unitOfWork, IWorkspaceRepositoryAssignments? assignments = null)
    : IFindingCommentPublicationStorage
{
    private const string ClaimedMessage = "Posting may still be in progress or may have completed. Check the pull request before posting another comment.";
    private const string UncertainClaim = "The comment claim outcome is uncertain. Check the pull request before posting again with the same operation key.";
    private const string UncertainCompletion = "The comment outcome may not have been recorded. Check the pull request before posting again with the same operation key.";

    /// <inheritdoc />
    public Task<FindingCommentReceipt?> FindReplayAsync(PostFindingComment command, PullRequestLocatorDto target,
        CancellationToken cancellationToken, PullRequestLocatorDto? observedTarget = null)
    {
        ArgumentNullException.ThrowIfNull(command);
        byte[] fingerprint = RegistrationFingerprint.ForComment(command, target);
        return unitOfWork.ReadAsync<FindingCommentReceipt?>(db =>
        {
            FindingCommentPublicationRow? row = db.PublicationStore.Find(command.OperationKey, cancellationToken);
            if (row is null)
            {
                return null;
            }

            FindingCommentReceipt receipt = ReadExactReceipt(row, command, target, observedTarget, fingerprint);
            return receipt.Status == FindingCommentStatus.Rejected ? null : receipt;
        }, cancellationToken);
    }

    /// <inheritdoc />
    public Task<FindingCommentClaim> ClaimAsync(PostFindingComment command, PullRequestLocatorDto target, CancellationToken cancellationToken,
        PullRequestLocatorDto? observedTarget = null, Guid? expectedOwner = null)
    {
        ArgumentNullException.ThrowIfNull(command);
        byte[] fingerprint = RegistrationFingerprint.ForComment(command, target);
        return unitOfWork.WriteAsync<FindingCommentClaim>(db =>
        {
            FindingCommentPublicationRow? row = db.PublicationStore.Find(command.OperationKey, cancellationToken);
            if (row is not null)
            {
                FindingCommentReceipt retained = ReadExactReceipt(row, command, target, observedTarget, fingerprint);

                if (retained.Status != FindingCommentStatus.Rejected)
                {
                    return new(new FindingCommentClaim(false, retained), HasWrite: false);
                }
            }

            Guid? catalogWorkspace = ReviewWriteScope.RequiresCatalogAssignment(assignments) ? command.WorkspaceId : null;
            ReviewWriteScope.RequireFinding(db, catalogWorkspace, command.FindingId, command.RevisionId, cancellationToken, expectedOwner);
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

    private static FindingCommentReceipt ReadExactReceipt(FindingCommentPublicationRow row, PostFindingComment command,
        PullRequestLocatorDto target, PullRequestLocatorDto? observedTarget, byte[] fingerprint)
    {
        FindingCommentReceipt retained = PublicationRowMapper.ToReceipt(row);
        if (!row.RequestFingerprint.AsSpan().SequenceEqual(fingerprint)
            && !MatchesClaim(row, command, target, retained, observedTarget))
        {
            throw new ReviewConflictException("The comment operation key already belongs to different content or placement.");
        }

        return retained;
    }

    private static bool MatchesClaim(FindingCommentPublicationRow row, PostFindingComment command, PullRequestLocatorDto target,
        FindingCommentReceipt retained, PullRequestLocatorDto? observedTarget)
    {
        PullRequestLocatorDto? original = retained.Comment?.PullRequest ?? PublicationRowMapper.ClaimTarget(row) ?? observedTarget;
        return target.Repository.Provider == "github" && original is not null && original.Repository.Provider == target.Repository.Provider
            && original.Repository.NativeRepositoryId == target.Repository.NativeRepositoryId && original.Reference == target.Reference
            && row.RequestFingerprint.AsSpan().SequenceEqual(RegistrationFingerprint.ForComment(command, original));
    }

    /// <inheritdoc />
    public Task<FindingCommentReceipt> CompleteAsync(FindingCommentReceipt receipt, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(receipt);
        return unitOfWork.WriteAsync<FindingCommentReceipt>(db =>
        {
            FindingCommentPublicationRow row = db.PublicationStore.Find(receipt.OperationKey, cancellationToken)
                ?? throw new InvalidDataException("The comment publication claim is missing.");
            if (row.Status == FindingCommentStatus.Posted)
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
