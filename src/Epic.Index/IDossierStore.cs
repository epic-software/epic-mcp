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
    IReadOnlyList<DossierEntry> ListDossiers(Guid workspaceId, string shortKey);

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
    DossierOutline ReadDossier(Guid workspaceId, string shortKey, Guid dossierId, Guid? revisionId);

    /// <summary>
    /// Reads adjacent revision snapshots so activity can show what changed.
    /// </summary>
    /// <remarks>Return descending sequences below the optional exclusive cursor, up to the requested limit.</remarks>
    DossierActivitySnapshot[] ReadDossierActivity(Guid workspaceId, string shortKey, Guid dossierId, int? beforeSequence, int limit);

    /// <summary>
    /// Loads only the requested pinned page and its statement revisions.
    /// </summary>
    (DossierPageSnapshot Page, DossierStatementDraft[] Statements) ReadDossierPage(Guid workspaceId, string shortKey,
        Guid dossierId, Guid revisionId, Guid pageId);

    /// <summary>
    /// Reads original bytes through the saved revision's source membership.
    /// </summary>
    byte[] ReadDossierSource(Guid workspaceId, string shortKey, Guid dossierId, Guid revisionId, DocumentId documentId);

    /// <summary>
    /// Commits an upload, its attachment, and any required initial summary in one transaction.
    /// </summary>
    /// <remarks>Check for a committed replay before applying the current dossier and folder admission rules.</remarks>
    /// <exception cref="UploadConflictException">The exact upload did not commit and cannot be admitted.</exception>
    DossierEntry UploadDossierSource(Guid workspaceId, string shortKey, Guid dossierId, Guid uploadRevisionId,
        Guid? folderId, MarkdownDocument document, byte[] bytes, string? executiveSummary, CancellationToken cancellationToken);

    /// <summary>
    /// Loads the original authored inputs so an editor can preserve embedded claims.
    /// </summary>
    DossierDraft EditDossier(Guid workspaceId, string shortKey, Guid dossierId);

}
