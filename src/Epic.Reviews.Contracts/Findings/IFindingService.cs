namespace Epic.Reviews.Contracts.Findings;

/// <summary>
/// Registers and reads Findings for the Finding tools.
/// </summary>
public interface IFindingService
{
    /// <summary>
    /// Registers a Finding once per operation key and answers a replay with the original registration.
    /// </summary>
    /// <param name="request">The registration command as the caller sent it.</param>
    /// <param name="cancellationToken">Cancels admission and persistence; it cannot undo a completed commit.</param>
    /// <returns>The committed Finding, or the original one when the same request is repeated.</returns>
    /// <exception cref="ArgumentNullException">The request is null.</exception>
    /// <exception cref="ReviewValidationException">
    /// The request breaks a rule, the repository is not registered, or the pull request does not target it.
    /// </exception>
    /// <exception cref="ReviewConflictException">
    /// The operation key or a revision identity already belongs to different content.
    /// </exception>
    /// <exception cref="ReviewStorageException">
    /// The store is unavailable, or the commit outcome is unknown and must be reconciled with the same operation key.
    /// </exception>
    /// <remarks>After a lost answer, repeat the same key and evidence. A new key would register a second Finding.</remarks>
    ValueTask<FindingResponse> RegisterAsync(RegisterFindingRequest request, CancellationToken cancellationToken);

    /// <summary>
    /// Reads one Finding with both pinned revisions.
    /// </summary>
    /// <param name="id">A retained identity, or a display identity such as FND-0001.</param>
    /// <param name="cancellationToken">Cancels the read.</param>
    /// <returns>The visible Finding with evidence detail.</returns>
    /// <exception cref="ReviewValidationException">The identity is null or blank.</exception>
    /// <exception cref="ReviewNotFoundException">No visible Finding matches the identity.</exception>
    /// <exception cref="ReviewStorageException">The store is unavailable or retained evidence fails validation.</exception>
    ValueTask<FindingResponse> GetAsync(string id, CancellationToken cancellationToken);

    /// <summary>
    /// Lists the most recent Findings, optionally filtered by title or description.
    /// </summary>
    /// <param name="text">A filter matched without case; null or blank means no filter.</param>
    /// <param name="cancellationToken">Cancels the query.</param>
    /// <returns>At most 100 summaries ordered by creation time descending, then by identity.</returns>
    /// <exception cref="ReviewStorageException">The store is unavailable.</exception>
    ValueTask<IReadOnlyList<FindingResponse>> QueryAsync(string? text, CancellationToken cancellationToken);
}
