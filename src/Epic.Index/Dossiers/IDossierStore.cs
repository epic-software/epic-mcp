using Epic.Index.Domain;

namespace Epic.Index;

/// <summary>
/// Keeps saved dossier compositions and their pinned reads in one persistence contract.
/// </summary>
public interface IDossierStore
{
    /// <summary>
    /// Lists the current saved dossier identities without reading page bodies.
    /// </summary>
    /// <param name="workspaceId">The registered workspace that owns the index.</param>
    /// <param name="shortKey">The workspace-relative index key.</param>
    /// <param name="cancellationToken">Cancels the read.</param>
    /// <returns>One entry per dossier, by title; empty when the index holds none.</returns>
    /// <exception cref="IndexNotFoundException">The workspace has no such index.</exception>
    Task<IReadOnlyList<DossierEntry>> ListDossiersAsync(Guid workspaceId, string shortKey, CancellationToken cancellationToken);

    /// <summary>
    /// Commits the full admitted composition or returns its prior result on an identical retry.
    /// </summary>
    /// <remarks>
    /// Compare the expected revision for new saves. A repeated revision ID must match its request hash;
    /// it must never overwrite a different composition. Retain supplied revision times rather than replay time.
    /// </remarks>
    DossierEntry SaveDossier(Guid workspaceId, string shortKey, DossierRevision revision, string requestHash,
        CancellationToken cancellationToken);

    /// <summary>
    /// Reads the main page and navigation map in one snapshot.
    /// </summary>
    /// <param name="workspaceId">The registered workspace that owns the index.</param>
    /// <param name="shortKey">The workspace-relative index key.</param>
    /// <param name="dossierId">The dossier to read.</param>
    /// <param name="revisionId">The saved revision, or null for the current revision.</param>
    /// <param name="cancellationToken">Cancels the read.</param>
    /// <returns>The outline pinned to the selected revision.</returns>
    Task<DossierOutline> ReadDossierAsync(Guid workspaceId, string shortKey, Guid dossierId, Guid? revisionId,
        CancellationToken cancellationToken);

    /// <summary>
    /// Reads adjacent revision snapshots so activity can show what changed.
    /// </summary>
    /// <remarks>Return descending sequences below the optional exclusive cursor, up to the requested limit.</remarks>
    /// <param name="workspaceId">The registered workspace that owns the index.</param>
    /// <param name="shortKey">The workspace-relative index key.</param>
    /// <param name="dossierId">The dossier whose history is read.</param>
    /// <param name="beforeSequence">An exclusive upper bound, or null to start at the newest revision.</param>
    /// <param name="limit">The largest number of revisions to return.</param>
    /// <param name="cancellationToken">Cancels the read.</param>
    /// <returns>The revisions in descending sequence order.</returns>
    Task<DossierActivitySnapshot[]> ReadDossierActivityAsync(Guid workspaceId, string shortKey, Guid dossierId, int? beforeSequence,
        int limit, CancellationToken cancellationToken);

    /// <summary>
    /// Loads only the requested pinned page and its statement revisions.
    /// </summary>
    /// <param name="workspaceId">The registered workspace that owns the index.</param>
    /// <param name="shortKey">The workspace-relative index key.</param>
    /// <param name="dossierId">The dossier that owns the page.</param>
    /// <param name="revisionId">The saved revision that pins the page.</param>
    /// <param name="pageId">The page identity.</param>
    /// <param name="cancellationToken">Cancels the read.</param>
    /// <returns>The page with its unexpanded Markdown and the statements it embeds.</returns>
    Task<(DossierPageSnapshot Page, DossierStatementDraft[] Statements)> ReadDossierPageAsync(Guid workspaceId, string shortKey,
        Guid dossierId, Guid revisionId, Guid pageId, CancellationToken cancellationToken);

    /// <summary>
    /// Reads original bytes through the saved revision's source membership.
    /// </summary>
    /// <param name="workspaceId">The registered workspace that owns the index.</param>
    /// <param name="shortKey">The workspace-relative index key.</param>
    /// <param name="dossierId">The dossier that attaches the document.</param>
    /// <param name="revisionId">The saved revision that attaches the document.</param>
    /// <param name="documentId">The document identity within the index.</param>
    /// <param name="cancellationToken">Cancels the read.</param>
    /// <returns>The original bytes of the upload.</returns>
    Task<byte[]> ReadDossierSourceAsync(Guid workspaceId, string shortKey, Guid dossierId, Guid revisionId, DocumentId documentId,
        CancellationToken cancellationToken);

    /// <summary>
    /// Commits an upload, its attachment, and any required initial summary in one transaction.
    /// </summary>
    /// <remarks>Check for a committed replay before applying the current dossier and folder admission rules.</remarks>
    /// <returns>The committed entry or the reason the store ruled out a commit for this exact request.</returns>
    UploadStoreResult<DossierEntry> UploadDossierSource(Guid workspaceId, string shortKey, Guid dossierId, Guid uploadRevisionId,
        Guid? folderId, MarkdownDocument document, byte[] bytes, string? executiveSummary, CancellationToken cancellationToken);

    /// <summary>
    /// Loads the original authored inputs so an editor can preserve embedded claims.
    /// </summary>
    /// <param name="workspaceId">The registered workspace that owns the index.</param>
    /// <param name="shortKey">The workspace-relative index key.</param>
    /// <param name="dossierId">The dossier to edit.</param>
    /// <param name="cancellationToken">Cancels the read.</param>
    /// <returns>The current composition as a draft.</returns>
    Task<DossierDraft> EditDossierAsync(Guid workspaceId, string shortKey, Guid dossierId, CancellationToken cancellationToken);

}
