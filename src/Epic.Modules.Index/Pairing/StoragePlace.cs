using Epic.Index;
using Epic.Index.Pairing;

namespace Epic.Modules.Index.Pairing;

/// <summary>
/// Gives the pairing the operations of one storage that it may use, and no others.
/// </summary>
/// <param name="storage">The Index operations over the storage.</param>
internal sealed class StoragePlace(IndexOperations storage) : IPairedPlace
{
    /// <inheritdoc />
    public IIndexRevisionLookup? RevisionLookup => storage.Dossiers as IIndexRevisionLookup;

    /// <inheritdoc/>
    /// <remarks>A storage that does not state what it offers, as the one on this PC, offers everything.</remarks>
    public Task RequireAsync(string operation, CancellationToken cancellationToken) =>
        storage.Dossiers is IIndexOffer offer ? offer.RequireAsync(operation, cancellationToken) : Task.CompletedTask;

    /// <inheritdoc/>
    /// <remarks>A storage that does not state what it offers, as the one on this PC, has room for every document.</remarks>
    public Task<bool> HasRoomForAsync(AdmitDocumentCommand document, long size, CancellationToken cancellationToken) =>
        storage.Dossiers is IIndexOffer offer ? offer.HasRoomForAsync(document, size, cancellationToken) : Task.FromResult(true);

    /// <inheritdoc/>
    public Task<IndexCatalog> CatalogAsync(CancellationToken cancellationToken) => storage.Catalogs.CatalogAsync(cancellationToken);

    /// <inheritdoc/>
    public Task<IndexSources> SourcesAsync(Guid workspaceId, string shortKey, CancellationToken cancellationToken) =>
        storage.Catalogs.SourcesAsync(workspaceId, shortKey, cancellationToken);

    /// <inheritdoc/>
    public Task<byte[]> ReadOriginalAsync(Guid workspaceId, string shortKey, string documentId, CancellationToken cancellationToken) =>
        storage.Documents.ReadOriginalAsync(workspaceId, shortKey, documentId, cancellationToken);

    /// <inheritdoc/>
    public Task<IReadOnlyList<DossierEntry>> ListDossiersAsync(Guid workspaceId, string shortKey, CancellationToken cancellationToken) =>
        storage.Dossiers.ListDossiersAsync(workspaceId, shortKey, cancellationToken);

    /// <inheritdoc/>
    public Task<DossierRead> ReadDossierAsync(Guid workspaceId, string shortKey, Guid dossierId, Guid? revisionId,
        CancellationToken cancellationToken) =>
        storage.Dossiers.ReadDossierAsync(workspaceId, shortKey, dossierId, revisionId, cancellationToken);

    /// <inheritdoc/>
    public Task<DossierDraft> EditDossierAsync(Guid workspaceId, string shortKey, Guid dossierId, CancellationToken cancellationToken) =>
        storage.Dossiers.EditDossierAsync(workspaceId, shortKey, dossierId, cancellationToken);

    /// <inheritdoc/>
    public Task<IndexEntry> CreateIndexAsync(Guid workspaceId, string shortKey, string title, string description,
        CancellationToken cancellationToken) =>
        storage.Catalogs.CreateIndexAsync(workspaceId, shortKey, title, description, cancellationToken);

    /// <inheritdoc/>
    public Task<IndexFolder> CreateFolderAsync(Guid workspaceId, string shortKey, string name, CancellationToken cancellationToken) =>
        storage.Catalogs.CreateFolderAsync(workspaceId, shortKey, name, cancellationToken);

    /// <inheritdoc/>
    public Task<AdmitDocumentResult> AdmitDocumentAsync(AdmitDocumentCommand command, CancellationToken cancellationToken) =>
        storage.Documents.AdmitDocumentAsync(command, cancellationToken);

    /// <inheritdoc/>
    public Task<DossierEntry> SaveDossierAsync(Guid workspaceId, string shortKey, DossierDraft draft, CancellationToken cancellationToken) =>
        storage.Dossiers.SaveDossierAsync(workspaceId, shortKey, draft, cancellationToken);
}
