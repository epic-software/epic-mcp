namespace Epic.Index.Pairing;

/// <summary>
/// Reads what the pairing needs of one place: this PC or the host.
/// </summary>
/// <remarks>
/// It holds the reads that a comparison, a plan and a run make, and no other operation of Epic Index. What takes this
/// and not <see cref="IPairedPlace"/>, such as a fetch for the host, cannot write there. Each operation is the one of the
/// same name of <see cref="IIndexCatalogs"/>, <see cref="IIndexDocuments"/>, <see cref="IIndexDossiers"/> or
/// <see cref="IIndexOffer"/>, with the same refusals.
/// </remarks>
public interface IPlaceReads
{
    /// <summary>
    /// Optional batch membership check. A storage without it serves the existing individual revision reads.
    /// </summary>
    IIndexRevisionLookup? RevisionLookup { get; }

    /// <inheritdoc cref="IIndexOffer.RequireAsync"/>
    Task RequireAsync(string operation, CancellationToken cancellationToken);

    /// <inheritdoc cref="IIndexOffer.HasRoomForAsync"/>
    Task<bool> HasRoomForAsync(AdmitDocumentCommand document, long size, CancellationToken cancellationToken);

    /// <inheritdoc cref="IIndexCatalogs.CatalogAsync(CancellationToken)"/>
    Task<IndexCatalog> CatalogAsync(CancellationToken cancellationToken);

    /// <inheritdoc cref="IIndexCatalogs.SourcesAsync(Guid, string, CancellationToken)"/>
    Task<IndexSources> SourcesAsync(Guid workspaceId, string shortKey, CancellationToken cancellationToken);

    /// <inheritdoc cref="IIndexDocuments.ReadOriginalAsync"/>
    Task<byte[]> ReadOriginalAsync(Guid workspaceId, string shortKey, string documentId, CancellationToken cancellationToken);

    /// <inheritdoc cref="IIndexDossiers.ListDossiersAsync"/>
    Task<IReadOnlyList<DossierEntry>> ListDossiersAsync(Guid workspaceId, string shortKey, CancellationToken cancellationToken);

    /// <inheritdoc cref="IIndexDossiers.ReadDossierAsync"/>
    Task<DossierRead> ReadDossierAsync(Guid workspaceId, string shortKey, Guid dossierId, Guid? revisionId, CancellationToken cancellationToken);

    /// <inheritdoc cref="IIndexDossiers.EditDossierAsync"/>
    Task<DossierDraft> EditDossierAsync(Guid workspaceId, string shortKey, Guid dossierId, CancellationToken cancellationToken);
}
