using Epic.Index;
using Epic.Index.Data.Sql.RowMappers;
using Epic.Index.Data.Sql.Rows;
using Epic.Index.Domain;
using Microsoft.EntityFrameworkCore;

namespace Epic.Index.Data.Sql.Stores;

/// <summary>
/// Looks up, lists and stages the folders of an index.
/// </summary>
/// <remarks>Bound to the context of one operation. Not safe for concurrent use.</remarks>
/// <param name="db">The operation-owned context.</param>
internal sealed class FolderStore(IndexDbContext db)
{
    /// <summary>
    /// Tells whether an index holds a folder.
    /// </summary>
    /// <param name="workspace">The workspace that owns the index.</param>
    /// <param name="shortKey">The workspace-relative index key.</param>
    /// <param name="folderId">The identity of the folder.</param>
    /// <returns>True when the folder is retained in that index.</returns>
    internal bool Exists(Guid workspace, string shortKey, Guid folderId) =>
        db.IndexFolders.Any(row => row.WorkspaceId == workspace && row.IndexKey == shortKey && row.FolderId == folderId);

    /// <summary>
    /// Tells whether an index already has a folder with a name, compared without regard to case.
    /// </summary>
    /// <param name="workspace">The workspace that owns the index.</param>
    /// <param name="shortKey">The workspace-relative index key.</param>
    /// <param name="name">The admitted folder name.</param>
    /// <returns>True when the name is in use.</returns>
    internal bool IsNameUsed(Guid workspace, string shortKey, string name)
    {
        var nameKey = IndexNameKey.Write(name);
        return db.IndexFolders.Any(row => row.WorkspaceId == workspace && row.IndexKey == shortKey && row.NameKey == nameKey);
    }

    /// <summary>
    /// Finds the folder of an index with a name, compared without regard to case.
    /// </summary>
    /// <param name="workspace">The workspace that owns the index.</param>
    /// <param name="shortKey">The workspace-relative index key.</param>
    /// <param name="name">The folder name.</param>
    /// <returns>The identity of the retained folder, or null when the index has none with that name.</returns>
    internal Guid? Find(Guid workspace, string shortKey, string name)
    {
        var nameKey = IndexNameKey.Write(name);
        return db.IndexFolders
            .Where(row => row.WorkspaceId == workspace && row.IndexKey == shortKey && row.NameKey == nameKey)
            .Select(row => (Guid?)row.FolderId).SingleOrDefault();
    }

    /// <summary>
    /// Lists the selected index's folders by name.
    /// </summary>
    /// <param name="workspace">The workspace that owns the index.</param>
    /// <param name="shortKey">The workspace-relative index key.</param>
    /// <param name="cancellationToken">Cancels the query.</param>
    /// <returns>The folders in name order.</returns>
    internal Task<IndexFolder[]> ListAsync(Guid workspace, string shortKey, CancellationToken cancellationToken) => db.IndexFolders
        .Where(row => row.WorkspaceId == workspace && row.IndexKey == shortKey)
        .OrderBy(row => row.Name).ThenBy(row => row.FolderId)
        .Select(row => new IndexFolder(row.FolderId, row.WorkspaceId, row.IndexKey, row.Name)).ToArrayAsync(cancellationToken);

    /// <summary>
    /// Stages a new folder.
    /// </summary>
    /// <param name="folder">The admitted folder with its identity.</param>
    /// <param name="workspace">The workspace that owns the index.</param>
    /// <param name="shortKey">The workspace-relative index key.</param>
    /// <remarks>Call it under the writer lock, after <see cref="IsNameUsed"/> said the name is free.</remarks>
    internal void Add(Folder folder, Guid workspace, string shortKey) =>
        db.IndexFolders.Add(CatalogRowMapper.ToRow(folder.Id, folder.Name, workspace, shortKey));

    /// <summary>
    /// Finds the folder a document goes to, or stages the one that has to be made for it.
    /// </summary>
    /// <param name="index">The retained index.</param>
    /// <param name="folder">The folder, in the way the caller names it.</param>
    /// <param name="made">Whether the folder is new. It then commits with its first document.</param>
    /// <returns>The folder identity, or <see langword="null"/> when the index has no such folder and it must not be made.</returns>
    /// <exception cref="IndexRuleException">The name of the new folder breaks a rule.</exception>
    /// <remarks>Call it under the writer lock.</remarks>
    internal Guid? Choose(IndexRow index, FolderChoice folder, out bool made)
    {
        made = false;
        if (folder is FolderChoice.ById chosen)
        {
            return Exists(index.WorkspaceId, index.IndexKey, chosen.FolderId) ? chosen.FolderId : null;
        }

        var named = (FolderChoice.Named)folder;
        if (Find(index.WorkspaceId, index.IndexKey, named.Name) is { } retained)
        {
            return retained;
        }

        if (!named.MakeWhenMissing)
        {
            return null;
        }

        // The index admits the name, as it does for a folder that is made on its own.
        Folder added = new KnowledgeIndex(index.WorkspaceId, index.IndexKey, index.Title, index.Description).CreateFolder(named.Name);
        Add(added, index.WorkspaceId, index.IndexKey);
        made = true;
        return added.Id;
    }
}
