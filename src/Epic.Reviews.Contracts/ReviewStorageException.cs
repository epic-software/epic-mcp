namespace Epic.Reviews.Contracts;

/// <summary>
/// Distinguishes unavailable storage from an uncertain decision commit.
/// </summary>
public enum ReviewStorageFailure
{
    /// <summary>
    /// No successful operation can be reported from the unavailable or corrupt store.
    /// </summary>
    Unavailable,
    /// <summary>
    /// Requires replay of the same verdict to discover whether the commit was retained.
    /// </summary>
    OutcomeUnknown
}

/// <summary>
/// Publishes storage failure semantics without exposing a provider-specific exception type.
/// </summary>
/// <param name="failure">The read-retry or decision-reconciliation category.</param>
/// <param name="message">The caller-facing failure explanation.</param>
/// <param name="innerException">The original provider or integrity failure retained for diagnostics.</param>
/// <remarks>
/// Unavailable storage requires recovery before retrying. An unknown decision outcome requires replay
/// of the same Flag identity and verdict; it does not justify issuing a different decision.
/// </remarks>
public sealed class ReviewStorageException(ReviewStorageFailure failure, string message, Exception innerException) : Exception(message, innerException)
{
    /// <summary>
    /// Determines whether to retry a read or reconcile the original verdict.
    /// </summary>
    public ReviewStorageFailure Failure { get; } = failure;
}
