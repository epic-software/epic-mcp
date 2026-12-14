using Epic.Index.Lists;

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

    /// <summary>
    /// Lists a bounded number of the indexes this host may serve behind a key, by workspace identity and then by key.
    /// </summary>
    /// <param name="after">The key the list starts behind, or null to start at the first index.</param>
    /// <param name="count">The most indexes to list, at least 1.</param>
    /// <param name="cancellationToken">Cancels the read.</param>
    /// <returns>The indexes whose key follows <paramref name="after"/>, at most <paramref name="count"/>.</returns>
    /// <exception cref="ArgumentOutOfRangeException"><paramref name="count"/> is less than 1.</exception>
    /// <remarks>
    /// It lists only what <see cref="CatalogAsync"/> lists, and pages as
    /// <see cref="IIndexFolderRepository.ListAsync(string, Guid?, int, CancellationToken)"/> states.
    /// </remarks>
    Task<IReadOnlyList<IndexEntry>> IndexesAsync(CatalogIndexKey? after, int count, CancellationToken cancellationToken);

    /// <summary>
    /// Lists a bounded number of the workspaces this host may serve behind a workspace identity, in the order of the identities.
    /// </summary>
    /// <param name="after">The identity the list starts behind, or null to start at the first workspace.</param>
    /// <param name="count">The most workspaces to list, at least 1.</param>
    /// <param name="cancellationToken">Cancels the read.</param>
    /// <returns>The workspaces whose identity follows <paramref name="after"/>, at most <paramref name="count"/>.</returns>
    /// <exception cref="ArgumentOutOfRangeException"><paramref name="count"/> is less than 1.</exception>
    /// <remarks>
    /// It lists only what <see cref="CatalogAsync"/> lists, and pages as
    /// <see cref="IIndexFolderRepository.ListAsync(string, Guid?, int, CancellationToken)"/> states.
    /// </remarks>
    Task<IReadOnlyList<IndexWorkspace>> WorkspacesAsync(Guid? after, int count, CancellationToken cancellationToken);
}
