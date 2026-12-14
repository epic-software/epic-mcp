using Epic.Index;
using Epic.Index.Data.EntityFramework.RowMappers;
using Epic.Index.Domain;
using Microsoft.EntityFrameworkCore;

namespace Epic.Index.Data.EntityFramework.Repositories;

/// <summary>
/// Looks up, lists and stages the folders of the indexes of one workspace.
/// </summary>
/// <remarks>Bound to the context of one operation. Not safe for concurrent use.</remarks>
/// <param name="db">The operation-owned context.</param>
/// <param name="workspace">The workspace every query is bound to.</param>
public sealed class FolderRepository(IndexDataContext db, Guid workspace) : IIndexFolderRepository
{
    /// <inheritdoc/>
    public Task<bool> ExistsAsync(string shortKey, Guid folderId, CancellationToken cancellationToken) =>
        db.IndexFolders.AnyAsync(row => row.WorkspaceId == workspace && IndexDataContext.SameText(row.IndexKey, shortKey) && row.FolderId == folderId, cancellationToken);

    /// <summary>
    /// Tells whether an index holds a folder, for a caller that holds a synchronous write.
    /// </summary>
    /// <param name="shortKey">The workspace-relative index key.</param>
    /// <param name="folderId">The identity of the folder.</param>
    /// <returns>True when the folder is retained in that index.</returns>
    public bool Exists(string shortKey, Guid folderId) =>
        db.IndexFolders.Any(row => row.WorkspaceId == workspace && IndexDataContext.SameText(row.IndexKey, shortKey) && row.FolderId == folderId);

    /// <inheritdoc/>
    public Task<Guid?> FindAsync(string shortKey, string name, CancellationToken cancellationToken) =>
        Named(shortKey, name).SingleOrDefaultAsync(cancellationToken);

    /// <summary>
    /// Finds the folder of an index by its name, for a caller that holds a synchronous write.
    /// </summary>
    /// <param name="shortKey">The workspace-relative index key.</param>
    /// <param name="name">The folder name.</param>
    /// <returns>The identity of the retained folder, or null when the index has none of that name.</returns>
    public Guid? Find(string shortKey, string name) => Named(shortKey, name).SingleOrDefault();

    /// <inheritdoc/>
    public async Task<IReadOnlyList<IndexFolder>> ListAsync(string shortKey, CancellationToken cancellationToken) => await db.IndexFolders
        .Where(row => row.WorkspaceId == workspace && IndexDataContext.SameText(row.IndexKey, shortKey))
        .OrderBy(row => row.Name).ThenBy(row => row.FolderId)
        .Select(row => new IndexFolder(row.FolderId, row.WorkspaceId, row.IndexKey, row.Name)).ToArrayAsync(cancellationToken)
        .ConfigureAwait(false);

    /// <inheritdoc/>
    public void Add(string shortKey, Folder folder)
    {
        ArgumentNullException.ThrowIfNull(folder);
        db.IndexFolders.Add(CatalogRowMapper.ToRow(folder.Id, folder.Name, workspace, shortKey));
    }

    private IQueryable<Guid?> Named(string shortKey, string name)
    {
        string nameKey = IndexNameKey.Write(name);
        return db.IndexFolders
            .Where(row => row.WorkspaceId == workspace && IndexDataContext.SameText(row.IndexKey, shortKey) && IndexDataContext.SameText(row.NameKey, nameKey))
            .Select(row => (Guid?)row.FolderId);
    }
}
