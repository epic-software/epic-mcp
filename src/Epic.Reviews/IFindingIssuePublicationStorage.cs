using Epic.Reviews.Contracts;
using Epic.Workspace.Contracts;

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
    /// Returns a matching opened or uncertain receipt before the caller validates a new dispatch.
    /// </summary>
    /// <param name="command">The original issue intent to check against the retained destination.</param>
    /// <param name="repository">The current verified repository identity.</param>
    /// <param name="cancellationToken">Cancels the read.</param>
    /// <returns>The retained receipt or null when the operation is new or was definitively refused.</returns>
    /// <exception cref="ReviewConflictException">The key belongs to a different intent.</exception>
    Task<FindingIssueReceipt?> FindReplayAsync(OpenFindingIssue command, ProviderRepositoryDto repository, CancellationToken cancellationToken);

    /// <summary>
    /// Claims the right to dispatch one issue, or answers with what was retained for its operation key.
    /// </summary>
    /// <param name="command">The intent to open the issue.</param>
    /// <param name="repository">The current verified repository identity for a new dispatch.</param>
    /// <param name="cancellationToken">Cancels before the claim commits.</param>
    /// <param name="repositoryUrl">The repository page verified by the provider.</param>
    /// <returns>
    /// A claim that permits dispatch when no uncertain or opened attempt reserves this Finding. A claim that
    /// forbids dispatch, with the retained receipt, for an opened or uncertain attempt.
    /// </returns>
    /// <exception cref="ReviewConflictException">
    /// The operation key already belongs to a different issue, or the Finding already has an opened issue
    /// under another key.
    /// </exception>
    /// <exception cref="ReviewStorageException">The store is unavailable, or the claim's commit outcome is unknown.</exception>
    Task<FindingIssueClaim> ClaimAsync(OpenFindingIssue command, ProviderRepositoryDto repository, CancellationToken cancellationToken, Uri? repositoryUrl = null);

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
