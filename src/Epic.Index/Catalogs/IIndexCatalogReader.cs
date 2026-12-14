namespace Epic.Index;

/// <summary>
/// Reads the workspaces and the indexes that an installation may serve.
/// </summary>
/// <remarks>A port of its own, because this read is bound to no single workspace.</remarks>
public interface IIndexCatalogReader
{
    /// <summary>
    /// Reads the destinations available for navigation.
    /// </summary>
    /// <param name="cancellationToken">Cancels the read.</param>
    /// <returns>The workspaces and indexes this host may serve, the indexes by title and then by key.</returns>
    Task<IndexCatalog> CatalogAsync(CancellationToken cancellationToken);
}
