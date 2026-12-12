using Epic.Reviews.Contracts;
using Epic.Reviews.Contracts.PullRequests;

namespace Epic.Reviews;

/// <summary>
/// Retains each attempt to publish a comment and its outcome.
/// </summary>
/// <remarks>
/// The claim is committed before any provider write and outlives the host process. Every operation owns its
/// context; instances are safe for concurrent calls.
/// </remarks>
public interface IFindingCommentPublicationStorage
{
    /// <summary>
    /// Reads an exact non-rejected attempt without claiming another provider dispatch.
    /// </summary>
    Task<FindingCommentReceipt?> FindReplayAsync(PostFindingComment command, PullRequestLocatorDto target,
        CancellationToken cancellationToken, PullRequestLocatorDto? observedTarget = null);

    /// <summary>
    /// Claims the right to dispatch one publication, or answers with what was retained for its operation key.
    /// </summary>
    /// <param name="command">The publication intent.</param>
    /// <param name="target">The verified destination for a new dispatch.</param>
    /// <param name="cancellationToken">Cancels before the claim commits.</param>
    /// <param name="observedTarget">A prior observation for claims recorded before their destination was stored.</param>
    /// <param name="expectedOwner">The durable workspace whose activity lease the caller holds, when available.</param>
    /// <returns>
    /// A claim that permits dispatch for a new key and for a key whose last attempt was rejected. A claim that
    /// forbids dispatch, with the retained receipt, for a posted or uncertain attempt.
    /// </returns>
    /// <exception cref="ReviewConflictException">The operation key already belongs to different content or placement.</exception>
    /// <exception cref="ReviewStorageException">The store is unavailable, or the claim's commit outcome is unknown.</exception>
    Task<FindingCommentClaim> ClaimAsync(PostFindingComment command, PullRequestLocatorDto target, CancellationToken cancellationToken,
        PullRequestLocatorDto? observedTarget = null, Guid? expectedOwner = null);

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
