using Epic.Index;

namespace Epic.Modules.Index.Pairing;

/// <summary>
/// Reads from one place what a comparison is computed from. It writes nothing.
/// </summary>
/// <param name="place">The Index operations of the place: this PC or the host.</param>
internal sealed class PlaceReader(IndexOperations place)
{
    /// <summary>
    /// Lists what the place holds of an index.
    /// </summary>
    /// <param name="index">The workspace ID and the short key.</param>
    /// <param name="cancellationToken">Cancels the reads.</param>
    /// <returns>
    /// The folders, the documents and the dossiers of the index, or a listing without an index when the catalog of the
    /// place does not list it.
    /// </returns>
    internal async Task<PlaceListing> ListAsync(IndexDestination index, CancellationToken cancellationToken)
    {
        IndexCatalog catalog = await place.Catalogs.CatalogAsync(cancellationToken);
        bool workspace = catalog.Workspaces.Any(listed => listed.Id == index.WorkspaceId);
        IndexEntry? entry = catalog.Indexes.FirstOrDefault(listed =>
            listed.WorkspaceId == index.WorkspaceId && string.Equals(listed.ShortKey, index.ShortKey, StringComparison.Ordinal));
        if (entry is null)
        {
            return PlaceListing.WithoutIndex(workspace);
        }

        IndexSources sources = await place.Catalogs.SourcesAsync(index.WorkspaceId, index.ShortKey, cancellationToken);
        IReadOnlyList<DossierEntry> dossiers =
            await place.Dossiers.ListDossiersAsync(index.WorkspaceId, index.ShortKey, cancellationToken);
        return new(workspace, entry, sources.Folders, sources.Documents, dossiers);
    }

    /// <summary>
    /// Asks whether the place holds a revision of a dossier, as its newest or as an earlier one.
    /// </summary>
    /// <param name="index">The workspace ID and the short key.</param>
    /// <param name="dossierId">The ID of the dossier.</param>
    /// <param name="revisionId">The ID of the revision.</param>
    /// <param name="cancellationToken">Cancels the read.</param>
    /// <returns><see langword="true"/> when the place holds the revision.</returns>
    internal async Task<bool> HoldsAsync(IndexDestination index, Guid dossierId, Guid revisionId, CancellationToken cancellationToken)
    {
        try
        {
            await place.Dossiers.ReadDossierAsync(index.WorkspaceId, index.ShortKey, dossierId, revisionId, cancellationToken);
            return true;
        }
        catch (IndexNotFoundException)
        {
            return false;
        }
    }

    /// <summary>
    /// Reads the IDs of the documents that the newest revision of a dossier names as sources.
    /// </summary>
    /// <param name="index">The workspace ID and the short key.</param>
    /// <param name="dossierId">The ID of the dossier.</param>
    /// <param name="cancellationToken">Cancels the read.</param>
    /// <returns>The document IDs.</returns>
    internal async Task<IReadOnlyList<string>> SourcesOfAsync(IndexDestination index, Guid dossierId, CancellationToken cancellationToken)
    {
        DossierRead dossier =
            await place.Dossiers.ReadDossierAsync(index.WorkspaceId, index.ShortKey, dossierId, null, cancellationToken);
        return [.. dossier.Sources.Select(source => source.Id)];
    }
}
