namespace Epic.Designer.Contracts;

/// <summary>
/// Reports an invalid Designer command or source selection.
/// </summary>
public sealed class DesignerValidationException(string message) : Exception(message);

/// <summary>
/// Reports a stale edit, incompatible link, or conflicting replay.
/// </summary>
/// <param name="message">The reconciliation message.</param>
/// <param name="innerException">The storage error that caused the conflict, if any.</param>
public sealed class DesignerConflictException(string message, Exception? innerException = null) : Exception(message, innerException);

/// <summary>
/// Reports a model or provider resource outside the caller's visible scope.
/// </summary>
public sealed class DesignerNotFoundException(string message) : Exception(message);

/// <summary>
/// Reports that configured source data could not be verified.
/// </summary>
/// <param name="message">The text a caller may see.</param>
/// <param name="innerException">The provider or transport failure behind the report, when there is one.</param>
public sealed class DesignerSourceException(string message, Exception? innerException = null) : Exception(message, innerException);

/// <summary>
/// Reports a storage failure and whether a write may have committed.
/// </summary>
/// <param name="message">The text a caller may see.</param>
/// <param name="outcomeUnknown">True when the failure came after the commit was attempted.</param>
/// <param name="innerException">The storage failure behind the report, when there is one.</param>
public sealed class DesignerStorageException(string message, bool outcomeUnknown, Exception? innerException = null)
    : Exception(message, innerException)
{
    /// <summary>
    /// Tells callers to verify the retained state before retrying.
    /// </summary>
    public bool OutcomeUnknown { get; } = outcomeUnknown;
}
