namespace Epic.Workspace.Contracts;

/// <summary>
/// Coordinates external mutations with workspace removal across hosts sharing a database.
/// </summary>
public interface IWorkspaceActivity
{
    /// <summary>
    /// Holds shared scope for external work or exclusive scope for deletion and recovery.
    /// </summary>
    IDisposable Acquire(Guid workspaceId, bool exclusive = false);
}

/// <summary>
/// Identifies contention separately from a lock that could not be opened.
/// </summary>
public sealed class WorkspaceActivityBusyException(Exception innerException)
    : IOException("Another operation is using this workspace.", innerException);
