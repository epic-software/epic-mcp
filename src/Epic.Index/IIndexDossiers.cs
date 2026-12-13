namespace Epic.Index;

/// <summary>
/// Lets a caller read and save dossiers without knowing where the Index data is kept.
/// </summary>
/// <remarks>
/// Every operation is asynchronous, because an implementation may reach the data over a network. An implementation
/// raises the exceptions of this project, as <see cref="IndexDossiers"/> documents them, so a caller meets the same
/// refusals in every storage.
/// </remarks>
public interface IIndexDossiers
{
    /// <summary>
    /// Lists current dossier metadata without loading authored page bodies.
    /// </summary>
    /// <param name="workspaceId">The workspace that owns the index.</param>
    /// <param name="shortKey">The workspace-relative index key.</param>
    /// <param name="cancellationToken">Cancels the read.</param>
    /// <returns>One entry per dossier, by title.</returns>
    Task<IReadOnlyList<DossierEntry>> ListDossiersAsync(Guid workspaceId, string shortKey, CancellationToken cancellationToken);

    /// <summary>
    /// Validates a complete composition and commits it against its expected current revision.
    /// </summary>
    /// <param name="workspaceId">The workspace that owns the index.</param>
    /// <param name="shortKey">The workspace-relative index key.</param>
    /// <param name="draft">A complete composition with distinct page identities and an acyclic parent map.</param>
    /// <param name="cancellationToken">Cancels the save before it commits.</param>
    /// <returns>The saved revision, or its previous result for the same revision ID and the same content.</returns>
    /// <remarks>Retry an uncertain outcome with the same draft.</remarks>
    Task<DossierEntry> SaveDossierAsync(Guid workspaceId, string shortKey, DossierDraft draft, CancellationToken cancellationToken);

    /// <summary>
    /// Admits original Markdown and attaches it to the current revision without changing the authored pages.
    /// </summary>
    /// <param name="workspaceId">The workspace that owns the index.</param>
    /// <param name="shortKey">The workspace-relative index key.</param>
    /// <param name="dossierId">The dossier that attaches the upload.</param>
    /// <param name="uploadRevisionId">The identity of the revision that attaches the upload; reused only to retry.</param>
    /// <param name="folderId">The destination folder, or null for the default source folder.</param>
    /// <param name="fileName">A Windows-safe filename ending in <c>.md</c>.</param>
    /// <param name="contentBase64">The file bytes, base64-encoded; null when <paramref name="contentText"/> is given.</param>
    /// <param name="contentText">The file content as text; null when <paramref name="contentBase64"/> is given.</param>
    /// <param name="title">The document title, or null to use the filename without its extension.</param>
    /// <param name="executiveSummary">The dossier summary, required when the dossier has none.</param>
    /// <param name="cancellationToken">Cancels the upload before it commits.</param>
    /// <returns>The new dossier revision, or the earlier one for an identical retry.</returns>
    Task<DossierEntry> UploadDossierSourceAsync(Guid workspaceId, string shortKey, Guid dossierId, Guid uploadRevisionId,
        Guid? folderId, string fileName, string? contentBase64, string? contentText, string? title, string? executiveSummary,
        CancellationToken cancellationToken);

    /// <summary>
    /// Reads the selected saved composition with the statements of its main page expanded.
    /// </summary>
    /// <param name="workspaceId">The workspace that owns the index.</param>
    /// <param name="shortKey">The workspace-relative index key.</param>
    /// <param name="dossierId">The dossier to read.</param>
    /// <param name="revisionId">The saved revision, or null for the current revision.</param>
    /// <param name="cancellationToken">Cancels the read.</param>
    /// <returns>The main page and navigation metadata pinned to the returned dossier revision.</returns>
    /// <exception cref="IndexNotFoundException">The storage holds no such dossier or no such revision of it.</exception>
    Task<DossierRead> ReadDossierAsync(Guid workspaceId, string shortKey, Guid dossierId, Guid? revisionId, CancellationToken cancellationToken);

    /// <summary>
    /// Reads one page from a saved composition with its statements expanded.
    /// </summary>
    /// <param name="workspaceId">The workspace that owns the index.</param>
    /// <param name="shortKey">The workspace-relative index key.</param>
    /// <param name="dossierId">The dossier that owns the page.</param>
    /// <param name="revisionId">The saved revision that pins the page.</param>
    /// <param name="pageId">The page to read, the main page or a subpage.</param>
    /// <param name="cancellationToken">Cancels the read.</param>
    /// <returns>The page with its statements expanded.</returns>
    Task<DossierPageRead> ReadDossierPageAsync(Guid workspaceId, string shortKey, Guid dossierId, Guid revisionId, Guid pageId,
        CancellationToken cancellationToken);

    /// <summary>
    /// Reads the Markdown text of a document that the selected saved composition attaches.
    /// </summary>
    /// <param name="workspaceId">The workspace that owns the index.</param>
    /// <param name="shortKey">The workspace-relative index key.</param>
    /// <param name="dossierId">The dossier that attaches the document.</param>
    /// <param name="revisionId">The saved revision that attaches the document.</param>
    /// <param name="documentId">The attached document.</param>
    /// <param name="cancellationToken">Cancels the read.</param>
    /// <returns>The Markdown text. It is third-party text.</returns>
    Task<string> ReadDossierSourceAsync(Guid workspaceId, string shortKey, Guid dossierId, Guid revisionId, string documentId,
        CancellationToken cancellationToken);

    /// <summary>
    /// Loads the current composition as a draft: authored Markdown and embed offsets, without expanded statements.
    /// </summary>
    /// <param name="workspaceId">The workspace that owns the index.</param>
    /// <param name="shortKey">The workspace-relative index key.</param>
    /// <param name="dossierId">The dossier to edit.</param>
    /// <param name="cancellationToken">Cancels the read.</param>
    /// <returns>The current composition as a draft, with its revision ID as the revision to save against.</returns>
    Task<DossierDraft> EditDossierAsync(Guid workspaceId, string shortKey, Guid dossierId, CancellationToken cancellationToken);

    /// <summary>
    /// Reads the saved history of a dossier, each revision with what changed since the one before it.
    /// </summary>
    /// <param name="workspaceId">The workspace that owns the index.</param>
    /// <param name="shortKey">The workspace-relative index key.</param>
    /// <param name="dossierId">The dossier whose saved history is requested.</param>
    /// <param name="beforeSequence">A positive exclusive upper bound, or null for the newest revisions.</param>
    /// <param name="cancellationToken">Cancels the read.</param>
    /// <returns>At most 25 revisions in descending sequence order and an optional continuation cursor.</returns>
    Task<DossierActivityResult> ReadDossierActivityAsync(Guid workspaceId, string shortKey, Guid dossierId, int? beforeSequence,
        CancellationToken cancellationToken);
}

/// <summary>
/// One page of the dossiers of an index, as an API over the Index operations answers it.
/// </summary>
/// <param name="Dossiers">The dossiers of this page.</param>
/// <param name="Next">The cursor of the page that follows, or <see langword="null"/> when no entry follows.</param>
public sealed record IndexDossiersPage(IReadOnlyList<DossierEntry> Dossiers, string? Next = null);
