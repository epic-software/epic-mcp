using Epic.Index.Domain;

namespace Epic.Index;

/// <summary>
/// Queries folders in the workspace snapshot.
/// </summary>
/// <remarks>A name is compared as <see cref="IndexNameKey"/> writes it, so without regard to case.</remarks>
public interface IIndexFolderQueries
{
    /// <summary>
    /// Tells whether an index holds a folder.
    /// </summary>
    /// <param name="shortKey">The workspace-relative index key.</param>
    /// <param name="folderId">The identity of the folder.</param>
    /// <param name="cancellationToken">Cancels the query.</param>
    /// <returns>True when the folder is retained in that index.</returns>
    Task<bool> ExistsAsync(string shortKey, Guid folderId, CancellationToken cancellationToken);

    /// <summary>
    /// Finds the folder of an index by its name.
    /// </summary>
    /// <param name="shortKey">The workspace-relative index key.</param>
    /// <param name="name">The folder name.</param>
    /// <param name="cancellationToken">Cancels the query.</param>
    /// <returns>The identity of the retained folder, or null when the index has none of that name.</returns>
    Task<Guid?> FindAsync(string shortKey, string name, CancellationToken cancellationToken);

    /// <summary>
    /// Lists the folders of an index by name.
    /// </summary>
    /// <param name="shortKey">The workspace-relative index key.</param>
    /// <param name="cancellationToken">Cancels the query.</param>
    /// <returns>The folders in name order, then by identity.</returns>
    Task<IReadOnlyList<IndexFolder>> ListAsync(string shortKey, CancellationToken cancellationToken);

    /// <summary>
    /// Lists a bounded number of the folders of an index behind a folder identity, in the order of the identities.
    /// </summary>
    /// <param name="shortKey">The workspace-relative index key.</param>
    /// <param name="after">The identity the list starts behind, or null to start at the first folder.</param>
    /// <param name="count">The most folders to list, at least 1.</param>
    /// <param name="cancellationToken">Cancels the query.</param>
    /// <returns>The folders whose identity follows <paramref name="after"/>, at most <paramref name="count"/>.</returns>
    /// <exception cref="ArgumentOutOfRangeException"><paramref name="count"/> is less than 1.</exception>
    /// <remarks>
    /// <para>
    /// This is the contract of every paged read of the storage ports. Fewer than <paramref name="count"/> entries say
    /// that the list ends there. The order is that of the keys as the storage compares them: the same for every call,
    /// and not necessarily the order of another storage. A key that no entry has is not an error: the read starts
    /// behind the place where such an entry would be.
    /// </para>
    /// <para>The list by name, <see cref="ListAsync(string, CancellationToken)"/>, stays for a reader that wants the whole list.</para>
    /// </remarks>
    Task<IReadOnlyList<IndexFolder>> ListAsync(string shortKey, Guid? after, int count, CancellationToken cancellationToken);
}

/// <summary>
/// Stages folders after the caller has checked the name.
/// </summary>
public interface IIndexFolderRepository : IIndexFolderQueries
{
    /// <summary>
    /// Stages a new folder.
    /// </summary>
    /// <param name="shortKey">The workspace-relative key of the index that gets the folder.</param>
    /// <param name="folder">The admitted folder. Its name is free in this unit.</param>
    void Add(string shortKey, Folder folder);
}
