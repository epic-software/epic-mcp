using Epic.Index;

namespace Epic.Modules.Index;

/// <summary>
/// Keeps document and dossier reads consistent across tools and resources.
/// </summary>
/// <param name="documents">Document use cases.</param>
/// <param name="dossiers">Dossier use cases.</param>
internal sealed class IndexReads(IIndexDocuments documents, IndexDossiers dossiers)
{
    /// <summary>
    /// Frames the requested document window as third-party text.
    /// </summary>
    internal async Task<DocumentTextResult> DocumentAsync(Guid workspaceId, string shortKey, string documentId, int offset, int limit,
        CancellationToken cancellationToken) =>
        DocumentTextResult.Read(await documents.ReadMarkdownAsync(workspaceId, shortKey, documentId, cancellationToken), offset, limit);

    /// <summary>
    /// Frames the requested window of a dossier's main page.
    /// </summary>
    internal async Task<DossierReadResult> DossierAsync(Guid workspaceId, string shortKey, Guid dossierId, Guid? revisionId, int offset, int limit,
        CancellationToken cancellationToken) =>
        DossierReadResult.From(await dossiers.ReadDossierAsync(workspaceId, shortKey, dossierId, revisionId, cancellationToken), offset, limit);
}
