namespace Epic.Workspace;

/// <summary>
/// Reports setup failures without exposing storage or filesystem implementation details.
/// </summary>
public sealed class WorkspaceSetupException(string message, bool draftUnavailable = false) : Exception(message)
{
    /// <summary>
    /// Indicates that the attempt has no available draft and cannot create a workspace.
    /// </summary>
    public bool DraftUnavailable { get; } = draftUnavailable;
}
