namespace Epic.Index;

/// <summary>
/// Names the workspace whose indexes a request acts on.
/// </summary>
/// <param name="WorkspaceId">ID of the workspace.</param>
public sealed record IndexWorkspaceScope(Guid WorkspaceId);

/// <summary>
/// Names one dossier of an index.
/// </summary>
/// <param name="Index">The index that holds the dossier.</param>
/// <param name="DossierId">ID of the dossier.</param>
public sealed record IndexDossierScope(IndexDestination Index, Guid DossierId);

/// <summary>
/// Writes and reads the addresses of what Index holds.
/// </summary>
/// <remarks>
/// <para>
/// An address names one thing without relying on a selected workspace or index:
/// <c>epic://index/{workspaceId}</c> is a workspace, <c>epic://index/{workspaceId}/{shortKey}</c> an index, and
/// <c>epic://index/{workspaceId}/{shortKey}/documents/{documentId}</c> a document, and
/// <c>epic://index/{workspaceId}/{shortKey}/dossiers/{dossierId}</c> a dossier at its newest revision.
/// </para>
/// <para>
/// An address names a thing, not a place: it says nothing of the storage that keeps the thing. An installation
/// with more than one storage decides where it reads an address, and says in the result where it read.
/// </para>
/// <para>
/// Reading checks the form only. Whether the thing exists is known to the store, inside the operation that uses it.
/// </para>
/// </remarks>
public static class IndexAddress
{
    /// <summary>
    /// What every address of Index starts with.
    /// </summary>
    public const string Prefix = "epic://index/";

    private const string Documents = "documents";
    private const string Dossiers = "dossiers";

    /// <summary>
    /// Gets the address of a workspace.
    /// </summary>
    /// <param name="workspaceId">ID of the workspace.</param>
    /// <returns>The address.</returns>
    public static string OfWorkspace(Guid workspaceId) => Prefix + workspaceId.ToString("D");

    /// <summary>
    /// Gets the address of an index.
    /// </summary>
    /// <param name="workspaceId">ID of the workspace that owns the index.</param>
    /// <param name="shortKey">Key of the index within its workspace.</param>
    /// <returns>The address.</returns>
    public static string OfIndex(Guid workspaceId, string shortKey) => $"{OfWorkspace(workspaceId)}/{shortKey}";

    /// <summary>
    /// Gets the address of a document.
    /// </summary>
    /// <param name="workspaceId">ID of the workspace that owns the index.</param>
    /// <param name="shortKey">Key of the index within its workspace.</param>
    /// <param name="documentId">ID of the document within the index.</param>
    /// <returns>The address.</returns>
    public static string OfDocument(Guid workspaceId, string shortKey, string documentId) =>
        $"{OfIndex(workspaceId, shortKey)}/{Documents}/{documentId}";

    /// <summary>
    /// Gets the address of a dossier at its newest revision.
    /// </summary>
    /// <param name="workspaceId">ID of the workspace that owns the index.</param>
    /// <param name="shortKey">Key of the index within its workspace.</param>
    /// <param name="dossierId">ID of the dossier.</param>
    /// <returns>The address.</returns>
    public static string OfDossier(Guid workspaceId, string shortKey, Guid dossierId) =>
        $"{OfIndex(workspaceId, shortKey)}/{Dossiers}/{dossierId:D}";

    /// <summary>
    /// Reads the address of a workspace.
    /// </summary>
    /// <param name="address">The address a caller gave.</param>
    /// <returns>The workspace, or <see langword="null"/> when the address does not have the form of a workspace address.</returns>
    public static IndexWorkspaceScope? ReadWorkspace(string? address) =>
        Segments(address) is [var workspace] && ReadId(workspace) is { } workspaceId ? new(workspaceId) : null;

    /// <summary>
    /// Reads the address of an index.
    /// </summary>
    /// <param name="address">The address a caller gave.</param>
    /// <returns>The index, or <see langword="null"/> when the address does not have the form of an index address.</returns>
    public static IndexDestination? ReadIndex(string? address) =>
        Segments(address) is [var workspace, var shortKey] && ReadId(workspace) is { } workspaceId ? new(workspaceId, shortKey) : null;

    /// <summary>
    /// Reads the address of a dossier.
    /// </summary>
    /// <param name="address">The address a caller gave.</param>
    /// <returns>The dossier, or <see langword="null"/> when the address does not have the form of a dossier address.</returns>
    public static IndexDossierScope? ReadDossier(string? address) =>
        Segments(address) is [var workspace, var shortKey, Dossiers, var dossier] && ReadId(workspace) is { } workspaceId
            && ReadId(dossier) is { } dossierId
            ? new(new(workspaceId, shortKey), dossierId)
            : null;

    // The parts after the prefix, or nothing when the text is no address of Index or has an empty part.
    private static string[]? Segments(string? address)
    {
        if (address is null || !address.StartsWith(Prefix, StringComparison.Ordinal))
        {
            return null;
        }

        string[] segments = address[Prefix.Length..].Split('/');
        return Array.Exists(segments, string.IsNullOrWhiteSpace) ? null : segments;
    }

    private static Guid? ReadId(string text) => Guid.TryParseExact(text, "D", out Guid id) && id != Guid.Empty ? id : null;
}
