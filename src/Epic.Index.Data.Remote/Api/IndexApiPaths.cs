using Epic.Index.Domain;

namespace Epic.Index.Data.Remote.Api;

/// <summary>
/// The paths of the Index API. Every value of a caller is escaped as one path segment.
/// </summary>
public static class IndexApiPaths
{
    /// <summary>
    /// The path of the catalog. It needs a token like every path of the API, so a host answers a request for it without
    /// one by naming how to sign in.
    /// </summary>
    public const string Catalog = "/api/index/catalog";

    /// <summary>
    /// The path of the answer in which a host states the version of its contract and the operations it offers.
    /// </summary>
    public const string Contract = "/api/index/contract";

    internal static string Indexes(Guid workspaceId) => $"/api/index/{workspaceId:D}";

    internal static string Sources(Guid workspaceId, string shortKey) => $"{Index(workspaceId, shortKey)}/sources";

    internal static string Folders(Guid workspaceId, string shortKey) => $"{Index(workspaceId, shortKey)}/folders";

    internal static string Upload(Guid workspaceId, string shortKey, Guid uploadId) => $"{Index(workspaceId, shortKey)}/uploads/{uploadId:D}";

    internal static string Document(Guid workspaceId, string shortKey, string documentId) =>
        $"{Index(workspaceId, shortKey)}/documents/{Segment(documentId, nameof(documentId))}";

    private static string Index(Guid workspaceId, string shortKey) => $"/api/index/{workspaceId:D}/{Segment(shortKey, nameof(shortKey))}";

    // The host decides which keys and IDs exist. Refused here is only what cannot be one segment of a path: no
    // value, and the two names that a path resolves away, which would turn the request into one for another resource.
    private static string Segment(string? value, string member)
    {
        IndexRuleException.RequireValue(value, member);
        return value is "" or "." or ".."
            ? throw new IndexRuleException($"'{member}' cannot be empty, '.' or '..'.", member)
            : Uri.EscapeDataString(value);
    }
}
