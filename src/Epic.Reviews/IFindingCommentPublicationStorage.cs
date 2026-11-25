using Epic.Reviews.Contracts;
using Epic.Reviews.Domain;
using Epic.Reviews.Domain.Base;
using Epic.Reviews.Domain.PullRequests;

namespace Epic.Reviews;

/// <summary>
/// Reads what a comment may be published for and retains each publication attempt and its outcome.
/// </summary>
/// <remarks>
/// The claim is committed before any provider write and outlives the host process. Every operation owns its
/// context; instances are safe for concurrent calls.
/// </remarks>
public interface IFindingCommentPublicationStorage
{
    /// <summary>
    /// Reads the revisions and the retained pull request of one Finding from a single committed state.
    /// </summary>
    /// <param name="workspaceId">The workspace whose registered repositories define the scope.</param>
    /// <param name="findingId">The retained Finding identity.</param>
    /// <param name="cancellationToken">Cancels the read.</param>
    /// <returns>The publication target, or null when the Finding is absent or belongs to another workspace.</returns>
    /// <exception cref="ReviewStorageException">The store is unavailable or retained evidence fails validation.</exception>
    Task<FindingPublicationTarget?> FindTargetAsync(Guid workspaceId, FindingId findingId, CancellationToken cancellationToken);

    /// <summary>
    /// Claims the right to dispatch one publication, or answers with what was retained for its operation key.
    /// </summary>
    /// <param name="command">The publication intent.</param>
    /// <param name="fingerprint">The 32-byte fingerprint of the intent and its target.</param>
    /// <param name="cancellationToken">Cancels before the claim commits.</param>
    /// <returns>
    /// A claim that permits dispatch for a new key and for a key whose last attempt was rejected. A claim that
    /// forbids dispatch, with the retained receipt, for a posted or uncertain attempt.
    /// </returns>
    /// <exception cref="ReviewConflictException">The operation key already belongs to different content or placement.</exception>
    /// <exception cref="ReviewStorageException">The store is unavailable, or the claim's commit outcome is unknown.</exception>
    Task<FindingCommentClaim> ClaimAsync(PostFindingComment command, ReadOnlyMemory<byte> fingerprint, CancellationToken cancellationToken);

    /// <summary>
    /// Records the outcome of a dispatched publication.
    /// </summary>
    /// <param name="receipt">The outcome for a previously claimed operation key.</param>
    /// <param name="cancellationToken">Cancels the write.</param>
    /// <returns>The retained receipt. A receipt that is already posted is returned unchanged.</returns>
    /// <exception cref="ReviewStorageException">
    /// The store is unavailable, the claim is missing, or the commit outcome of the recording is unknown.
    /// </exception>
    Task<FindingCommentReceipt> CompleteAsync(FindingCommentReceipt receipt, CancellationToken cancellationToken);
}

/// <summary>
/// Tells the publisher whether it may dispatch, and with which receipt.
/// </summary>
/// <param name="Dispatch">True when this caller owns the dispatch; false when a retained receipt answers it.</param>
/// <param name="Receipt">The receipt to complete after dispatch, or the retained receipt to return.</param>
public sealed record FindingCommentClaim(bool Dispatch, FindingCommentReceipt Receipt);

/// <summary>
/// Describes what a comment on a Finding may cite and where it is sent.
/// </summary>
/// <param name="RepositoryId">The catalog repository the Finding belongs to.</param>
/// <param name="InitialRevision">The initial evidence, verified against its digest.</param>
/// <param name="CurrentRevision">The current evidence, verified against its digest.</param>
/// <param name="PullRequest">The retained pull request, or null when the Finding has none.</param>
public sealed record FindingPublicationTarget(Guid RepositoryId, ConcernContentRevision InitialRevision,
    ConcernContentRevision CurrentRevision, PullRequestIdentity? PullRequest);
