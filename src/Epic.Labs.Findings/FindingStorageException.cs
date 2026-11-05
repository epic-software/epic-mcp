namespace Epic.Labs.Findings;

/// <summary>
/// Lets adapters distinguish storage failures without depending on a client protocol.
/// </summary>
public enum FindingStorageFailure
{
    /// <summary>Allows a caller to reload before retrying a conflicting edit.</summary>
    Conflict,
    /// <summary>Prevents an unavailable or corrupt store from appearing empty.</summary>
    Unavailable,
    /// <summary>Requires reconciliation with the original operation key after response loss.</summary>
    OutcomeUnknown
}

/// <summary>
/// Carries storage failure semantics to the outer adapter without exposing provider types.
/// </summary>
public sealed class FindingStorageException(FindingStorageFailure failure, string message, Exception innerException) : Exception(message, innerException)
{
    /// <summary>
    /// Allows each adapter to choose its own error representation.
    /// </summary>
    public FindingStorageFailure Failure { get; } = failure;
}
