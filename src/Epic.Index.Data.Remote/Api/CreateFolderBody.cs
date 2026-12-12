namespace Epic.Index.Data.Remote.Api;

/// <summary>
/// The body of a request to create a folder. Workspace and index are named by the path.
/// </summary>
internal sealed record CreateFolderBody(string Name);
