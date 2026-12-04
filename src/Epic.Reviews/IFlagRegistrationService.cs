using Epic.Reviews.Contracts;

namespace Epic.Reviews;

/// <summary>
/// Raises Flags and replaces their evidence for the Flag tools.
/// </summary>
public interface IFlagRegistrationService
{
    /// <summary>
    /// Raises a Flag with available verified provenance and answers an identical repeat with the original registration.
    /// </summary>
    /// <param name="request">The registration command as the caller sent it.</param>
    /// <param name="cancellationToken">Cancels admission, hosted verification and persistence before the commit completes.</param>
    /// <returns>The retained Flag with its display identity.</returns>
    /// <exception cref="ArgumentNullException">The request is null.</exception>
    /// <exception cref="ReviewValidationException">
    /// The request breaks a rule, or the repository is not registered in the selected workspace.
    /// </exception>
    /// <exception cref="ReviewConflictException">
    /// The Flag identity already belongs to a different registration, or the checkout resolves to another hosted repository.
    /// </exception>
    /// <exception cref="InvalidOperationException">The hosted verifier reports a different commit than requested.</exception>
    /// <exception cref="OperationCanceledException">The supplied token was canceled before the write completed.</exception>
    /// <exception cref="ReviewStorageException">
    /// The store is unavailable, or the commit outcome is unknown and must be reconciled with the same Flag identity.
    /// </exception>
    Task<RegisteredFlag> RegisterAsync(RegisterFlag request, CancellationToken cancellationToken);

    /// <summary>
    /// Replaces the evidence of a Flag that has no verdict yet.
    /// </summary>
    /// <param name="request">The retained Flag, the selected workspace and the complete replacement evidence.</param>
    /// <param name="cancellationToken">Cancels admission and persistence; it cannot undo a completed commit.</param>
    /// <returns>The retained Flag with the identity of its current revision.</returns>
    /// <exception cref="ArgumentNullException">The request is null.</exception>
    /// <exception cref="ReviewValidationException">The request breaks a rule.</exception>
    /// <exception cref="FlagNotFoundException">The Flag is absent from the selected workspace.</exception>
    /// <exception cref="ReviewConflictException">
    /// The Flag already has a verdict, the request rewrites a revision identity, or another writer changed the Flag first.
    /// </exception>
    /// <exception cref="ReviewStorageException">
    /// The store is unavailable, or the commit outcome is unknown and must be reconciled with the same revision.
    /// </exception>
    Task<RegisteredFlag> ReviseAsync(ReviseFlag request, CancellationToken cancellationToken);
}
