namespace Epic.Workspace.Contracts;

/// <summary>
/// Allows callers of Workspace operations to decide whether they can safely retry a storage failure.
/// </summary>
/// <param name="outcomeUnknown">True when the failure came after the commit was attempted.</param>
/// <param name="innerException">The storage failure behind the report, when there is one.</param>
public sealed class WorkspaceStorageException(bool outcomeUnknown, Exception? innerException = null) : Exception(outcomeUnknown
    ? "The Workspace commit could not be confirmed. Read the stored state before retrying."
    : "Workspace storage is temporarily unavailable.", innerException)
{
    /// <summary>
    /// Indicates that the transaction reached its commit phase before reporting a failure.
    /// </summary>
    public bool OutcomeUnknown { get; } = outcomeUnknown;
}
