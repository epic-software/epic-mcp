namespace Epic.Index.Data.Remote.Api;

/// <summary>
/// The body of a request to create an index. The workspace is named by the path.
/// </summary>
internal sealed record CreateIndexBody(string ShortKey, string Title, string Description);
