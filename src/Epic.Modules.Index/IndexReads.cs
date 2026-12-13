using Epic.Index;

namespace Epic.Modules.Index;

/// <summary>
/// Keeps document and dossier reads consistent across tools and resources.
/// </summary>
/// <param name="storages">The Index operations of each storage of the installation.</param>
internal sealed class IndexReads(IndexStorages storages)
{
    /// <summary>
    /// Frames the requested document window as third-party text.
    /// </summary>
    /// <param name="storage">The storage that keeps the index, or <see langword="null"/> for the installation's own.</param>
    /// <param name="workspaceId">The workspace that owns the index.</param>
    /// <param name="shortKey">The key of the index within the workspace.</param>
    /// <param name="documentId">The document to read.</param>
    /// <param name="offset">The character position to start reading at.</param>
    /// <param name="limit">The most characters to return.</param>
    /// <param name="cancellationToken">Cancels the read.</param>
    /// <returns>One window of the Markdown.</returns>
    internal async Task<DocumentTextResult> DocumentAsync(IndexStorage? storage, Guid workspaceId, string shortKey, string documentId,
        int offset, int limit, CancellationToken cancellationToken) =>
        DocumentTextResult.Read(
            await storages.For(storage).Documents.ReadMarkdownAsync(workspaceId, shortKey, documentId, cancellationToken), offset, limit);

    /// <summary>
    /// Frames the requested window of a dossier's main page.
    /// </summary>
    /// <param name="storage">The storage that keeps the index, or <see langword="null"/> for the installation's own.</param>
    /// <param name="workspaceId">The workspace that owns the index.</param>
    /// <param name="shortKey">The key of the index within the workspace.</param>
    /// <param name="dossierId">The dossier to read.</param>
    /// <param name="revisionId">The revision to read, or <see langword="null"/> for the current one.</param>
    /// <param name="offset">The character position of the main page to start reading at.</param>
    /// <param name="limit">The most characters of the main page to return.</param>
    /// <param name="cancellationToken">Cancels the read.</param>
    /// <returns>The entry view of the revision.</returns>
    internal async Task<DossierReadResult> DossierAsync(IndexStorage? storage, Guid workspaceId, string shortKey, Guid dossierId, Guid? revisionId,
        int offset, int limit, CancellationToken cancellationToken) =>
        DossierReadResult.From(
            await storages.For(storage).Dossiers.ReadDossierAsync(workspaceId, shortKey, dossierId, revisionId, cancellationToken), offset, limit);
}
