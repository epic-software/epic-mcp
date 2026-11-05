namespace Epic.Labs.Workspace;

/// <summary>
/// Reports setup failures without exposing storage or filesystem implementation details.
/// </summary>
internal sealed class WorkspaceSetupException(string message) : Exception(message);
