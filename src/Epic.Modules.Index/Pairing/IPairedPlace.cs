using Epic.Index;

namespace Epic.Modules.Index.Pairing;

/// <summary>
/// Reads and writes what the pairing needs of one place: this PC or the host.
/// </summary>
/// <remarks>
/// The writes are the four that carry an index over: the index, a folder, a document under the ID it has in the other
/// place, and a dossier revision. An upload, a summary and the rendered pages of a dossier have no part in it, so
/// nothing in the pairing can call them, and a test double implements only what the pairing may use.
/// <see cref="StoragePlace"/> makes one from the operations of a storage.
/// </remarks>
internal interface IPairedPlace : IPlaceReads
{
    /// <inheritdoc cref="IIndexCatalogs.CreateIndexAsync"/>
    Task<IndexEntry> CreateIndexAsync(Guid workspaceId, string shortKey, string title, string description, CancellationToken cancellationToken);

    /// <inheritdoc cref="IIndexCatalogs.CreateFolderAsync"/>
    Task<IndexFolder> CreateFolderAsync(Guid workspaceId, string shortKey, string name, CancellationToken cancellationToken);

    /// <inheritdoc cref="IIndexDocuments.AdmitDocumentAsync"/>
    Task<AdmitDocumentResult> AdmitDocumentAsync(AdmitDocumentCommand command, CancellationToken cancellationToken);

    /// <inheritdoc cref="IIndexDossiers.SaveDossierAsync"/>
    Task<DossierEntry> SaveDossierAsync(Guid workspaceId, string shortKey, DossierDraft draft, CancellationToken cancellationToken);
}
