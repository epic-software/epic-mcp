using Epic.Index.Domain;

namespace Epic.Index;

/// <summary>
/// Finds and keeps the folders of the indexes of one unit of work.
/// </summary>
/// <remarks>A name is compared as <see cref="IndexNameKey"/> writes it, so without regard to case.</remarks>
public interface IIndexFolderRepository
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
    /// Stages a new folder.
    /// </summary>
    /// <param name="shortKey">The workspace-relative key of the index that gets the folder.</param>
    /// <param name="folder">The admitted folder. Its name is free in this unit.</param>
    void Add(string shortKey, Folder folder);
}
