namespace Epic.Reviews;

/// <summary>
/// Lets adapters distinguish storage failures without depending on a client protocol.
/// </summary>
public enum FindingStorageFailure
{
    /// <summary>
    /// Allows a caller to reload before retrying a conflicting edit.
    /// </summary>
    Conflict,
    /// <summary>
    /// Prevents an unavailable or corrupt store from appearing empty.
    /// </summary>
    Unavailable,
    /// <summary>
    /// Requires reconciliation with the original operation key after response loss.
    /// </summary>
    OutcomeUnknown
}

/// <summary>
/// Carries storage failure semantics to the outer adapter without exposing provider types.
/// </summary>
/// <param name="failure">The recovery category for the outer adapter.</param>
/// <param name="message">The caller-facing failure explanation.</param>
/// <param name="innerException">The underlying provider or integrity failure retained for diagnostics.</param>
public sealed class FindingStorageException(FindingStorageFailure failure, string message, Exception innerException) : Exception(message, innerException)
{
    /// <summary>
    /// Selects conflict, unavailable-store or uncertain-commit recovery at the transport boundary.
    /// </summary>
    public FindingStorageFailure Failure { get; } = failure;
}
