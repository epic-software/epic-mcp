using Epic.Index.Domain;

namespace Epic.Index;

/// <summary>
/// Keeps Index use cases independent of storage and transaction details.
/// </summary>
/// <remarks>
/// Implementations enforce workspace and index scope on every lookup. Upload metadata and bytes must
/// commit together. Returned arrays and DTOs are request snapshots; callers must not mutate them while in use.
/// Read failures and write conflicts use argument or operation exceptions; adapter failures use
/// <see cref="IndexStorageException"/>. Cancellation propagates and can leave the caller uncertain of a commit.
/// </remarks>
public interface IIndexStorageService
{
    /// <summary>
    /// Reads a consistent view of destinations and uploads.
    /// </summary>
    IndexCatalog Catalog();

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
    DossierEntry SaveDossier(Guid workspaceId, string shortKey, DossierDraft draft, string requestHash,
        DateTimeOffset createdAtUtc, CancellationToken cancellationToken);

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
    DossierEntry UploadDossierSource(Guid workspaceId, string shortKey, Guid dossierId, Guid uploadRevisionId,
        Guid? folderId, MarkdownDocument document, byte[] bytes, string? executiveSummary, CancellationToken cancellationToken);

    /// <summary>
    /// Loads the original authored inputs so an editor can preserve embedded claims.
    /// </summary>
    DossierDraft EditDossier(Guid workspaceId, string shortKey, Guid dossierId);

    /// <summary>
    /// Persists an admitted index under a registered workspace.
    /// </summary>
    void CreateIndex(KnowledgeIndex index, CancellationToken cancellationToken);

    /// <summary>
    /// Persists an admitted folder under an existing index.
    /// </summary>
    void CreateFolder(Guid workspaceId, string shortKey, Folder folder);

    /// <summary>
    /// Commits metadata and bytes together, returning false only on a document ID collision.
    /// </summary>
    /// <remarks>Filename conflicts and invalid destinations throw. A false result permits an identity retry without a partial upload.</remarks>
    bool TryUpload(Guid workspaceId, string shortKey, Guid folderId, MarkdownDocument document, byte[] bytes, CancellationToken cancellationToken);

    /// <summary>
    /// Reads the verified bytes of a document scoped to the selected index.
    /// </summary>
    /// <remarks>Verify retained byte count and digest before returning content.</remarks>
    byte[] ReadDocument(Guid workspaceId, string shortKey, DocumentId id);

    /// <summary>
    /// Reads the verified bytes tied to an active summary request.
    /// </summary>
    byte[] ReadSummarySource(Guid requestId);

    /// <summary>
    /// Replaces a document's previous request with a new reservation.
    /// </summary>
    void ReserveSummary(Guid workspaceId, string shortKey, DocumentId id, IndexSummaryReservation reservation);

    /// <summary>
    /// Reads the current status of a summary request.
    /// </summary>
    IndexSummaryStatus SummaryStatus(Guid requestId);

    /// <summary>
    /// Completes a request atomically or returns its previously committed summary.
    /// </summary>
    IndexDocumentSummary CompleteSummary(Guid requestId, IndexSummaryUpdate update);
}

/// <summary>
/// Projects the workspace destinations and their completed uploads.
/// </summary>
public sealed record IndexCatalog(IReadOnlyList<IndexWorkspace> Workspaces, IReadOnlyList<IndexEntry> Indexes,
    IReadOnlyList<IndexFolder> Folders, IReadOnlyList<IndexDocument> Documents);

/// <summary>
/// Identifies the registered workspace that owns indexes.
/// </summary>
public sealed record IndexWorkspace(Guid Id, string Code, string Name);

/// <summary>
/// Identifies a workspace-relative index.
/// </summary>
public sealed record IndexEntry(Guid WorkspaceId, string ShortKey, string Title, string Description);

/// <summary>
/// Identifies a folder within the selected index.
/// </summary>
public sealed record IndexFolder(Guid Id, Guid WorkspaceId, string IndexKey, string Name);

/// <summary>
/// Describes a completed upload without exposing storage details.
/// </summary>
public sealed record IndexDocument(string Id, Guid FolderId, string Title, string Description, long Size, string OriginalFileName);

/// <summary>
/// Identifies a pending conversation summary and its title policy.
/// </summary>
public sealed record IndexSummaryReservation(Guid RequestId, bool SuggestTitle);

/// <summary>
/// Reports whether a reservation produced a saved summary.
/// </summary>
public sealed record IndexSummaryStatus(bool Completed, string Title, string Description);

/// <summary>
/// Returns the document metadata committed for a summary request.
/// </summary>
public sealed record IndexDocumentSummary(string Title, string Description);

/// <summary>
/// Applies a validated summary while respecting the reservation's title policy.
/// </summary>
public sealed record IndexSummaryUpdate(string Description, string? SuggestedTitle)
{
    /// <summary>
    /// Preserves the current title unless the request permits a replacement.
    /// </summary>
    public string TitleFor(bool suggestTitle, string currentTitle) =>
        suggestTitle && !string.IsNullOrWhiteSpace(SuggestedTitle) ? SuggestedTitle : currentTitle;
}

/// <summary>
/// Reports a storage failure without exposing a database error to callers.
/// </summary>
public sealed class IndexStorageException(string message, Exception? inner = null) : Exception(message, inner);
