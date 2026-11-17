using Epic.Reviews.Contracts;

namespace Epic.Reviews;

/// <summary>
/// Retains each attempt to open an issue for a Finding and its outcome.
/// </summary>
/// <remarks>
/// The claim is committed before any provider write and outlives the host process. A Finding keeps at most one
/// opened issue. Every operation owns its context; instances are safe for concurrent calls.
/// </remarks>
public interface IFindingIssuePublicationStorage
{
    /// <summary>
    /// Claims the right to dispatch one issue, or answers with what was retained for its operation key.
    /// </summary>
    /// <param name="command">The intent to open the issue.</param>
    /// <param name="fingerprint">The 32-byte fingerprint of the intent and its target repository.</param>
    /// <param name="cancellationToken">Cancels before the claim commits.</param>
    /// <returns>
    /// A claim that permits dispatch for a new key and for a key whose last attempt was rejected. A claim that
    /// forbids dispatch, with the retained receipt, for an opened or uncertain attempt.
    /// </returns>
    /// <exception cref="ReviewConflictException">
    /// The operation key already belongs to a different issue, or the Finding already has an opened issue
    /// under another key.
    /// </exception>
    /// <exception cref="ReviewStorageException">The store is unavailable, or the claim's commit outcome is unknown.</exception>
    Task<FindingIssueClaim> ClaimAsync(OpenFindingIssue command, ReadOnlyMemory<byte> fingerprint, CancellationToken cancellationToken);

    /// <summary>
    /// Records the outcome of a dispatched issue.
    /// </summary>
    /// <param name="receipt">The outcome for a previously claimed operation key.</param>
    /// <param name="cancellationToken">Cancels the write.</param>
    /// <returns>The retained receipt. A receipt that is already opened is returned unchanged.</returns>
    /// <exception cref="ReviewStorageException">The store is unavailable or the claim is missing.</exception>
    Task<FindingIssueReceipt> CompleteAsync(FindingIssueReceipt receipt, CancellationToken cancellationToken);
}

/// <summary>
/// Tells the publisher whether it may dispatch, and with which receipt.
/// </summary>
/// <param name="Dispatch">True when this caller owns the dispatch; false when a retained receipt answers it.</param>
/// <param name="Receipt">The receipt to complete after dispatch, or the retained receipt to return.</param>
public sealed record FindingIssueClaim(bool Dispatch, FindingIssueReceipt Receipt);
