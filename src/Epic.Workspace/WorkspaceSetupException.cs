namespace Epic.Workspace;

/// <summary>
/// Reports setup failures without exposing storage or filesystem implementation details.
/// </summary>
public sealed class WorkspaceSetupException(string message) : Exception(message);
