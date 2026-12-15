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

    /// <summary>
    /// The path at which a host issues a view ticket of the signed-in person, with a POST that carries no body.
    /// </summary>
    public const string ViewTickets = "/api/index/view-tickets";

    /// <summary>
    /// The name of the query value that holds the revision of a dossier to read.
    /// </summary>
    public const string RevisionParameter = "revision";

    /// <summary>
    /// The name of the query value that holds the sequence below which the history of a dossier is read.
    /// </summary>
    public const string BeforeParameter = "before";

    internal static string Indexes(Guid workspaceId) => $"/api/index/{workspaceId:D}";

    internal static string Sources(Guid workspaceId, string shortKey) => $"{Index(workspaceId, shortKey)}/sources";

    internal static string Folders(Guid workspaceId, string shortKey) => $"{Index(workspaceId, shortKey)}/folders";

    internal static string Upload(Guid workspaceId, string shortKey, Guid uploadId) => $"{Index(workspaceId, shortKey)}/uploads/{uploadId:D}";

    internal static string Document(Guid workspaceId, string shortKey, string documentId) =>
        $"{Index(workspaceId, shortKey)}/documents/{Segment(documentId, nameof(documentId))}";

    internal static string DocumentOriginal(Guid workspaceId, string shortKey, string documentId) =>
        $"{Document(workspaceId, shortKey, documentId)}/original";

    internal static string Dossiers(Guid workspaceId, string shortKey) => $"{Index(workspaceId, shortKey)}/dossiers";

    internal static string Dossier(Guid workspaceId, string shortKey, Guid dossierId) => $"{Dossiers(workspaceId, shortKey)}/{dossierId:D}";

    internal static string DossierRevision(Guid workspaceId, string shortKey, Guid dossierId, Guid revisionId) =>
        $"{Dossier(workspaceId, shortKey, dossierId)}/revisions/{revisionId:D}";

    internal static string DossierPage(Guid workspaceId, string shortKey, Guid dossierId, Guid revisionId, Guid pageId) =>
        $"{DossierRevision(workspaceId, shortKey, dossierId, revisionId)}/pages/{pageId:D}";

    internal static string DossierSource(Guid workspaceId, string shortKey, Guid dossierId, Guid revisionId, string documentId) =>
        $"{DossierRevision(workspaceId, shortKey, dossierId, revisionId)}/sources/{Segment(documentId, nameof(documentId))}";

    internal static string DossierDraft(Guid workspaceId, string shortKey, Guid dossierId) => $"{Dossier(workspaceId, shortKey, dossierId)}/draft";

    internal static string DossierActivity(Guid workspaceId, string shortKey, Guid dossierId) =>
        $"{Dossier(workspaceId, shortKey, dossierId)}/activity";

    internal static string DossierUpload(Guid workspaceId, string shortKey, Guid dossierId, Guid uploadRevisionId) =>
        $"{Dossier(workspaceId, shortKey, dossierId)}/uploads/{uploadRevisionId:D}";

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
