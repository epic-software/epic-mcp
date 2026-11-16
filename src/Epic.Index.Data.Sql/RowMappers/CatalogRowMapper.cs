using Epic.Index.Data.Sql.Rows;
using Epic.Index.Data.Sql.StoredFormats;
using Epic.Index.Domain;

namespace Epic.Index.Data.Sql.RowMappers;

/// <summary>
/// Builds the rows of indexes and folders.
/// </summary>
/// <remarks>The functions hold no state and are safe from any thread.</remarks>
internal static class CatalogRowMapper
{
    /// <summary>
    /// Writes an admitted index as its row.
    /// </summary>
    /// <param name="index">The admitted index.</param>
    /// <param name="workspace">The registered workspace that owns the index.</param>
    /// <returns>A new row.</returns>
    internal static IndexRow ToRow(KnowledgeIndex index, Guid workspace) => new()
    {
        WorkspaceId = workspace,
        IndexKey = index.ShortKey,
        Title = index.Title,
        Description = index.Description
    };

    /// <summary>
    /// Writes a folder as its row, with the key that keeps its name unique without regard to case.
    /// </summary>
    /// <param name="folderId">The identity of the folder.</param>
    /// <param name="name">The admitted folder name.</param>
    /// <param name="workspace">The workspace that owns the index.</param>
    /// <param name="shortKey">The workspace-relative index key.</param>
    /// <returns>A new row.</returns>
    internal static IndexFolderRow ToRow(Guid folderId, string name, Guid workspace, string shortKey) => new()
    {
        FolderId = folderId,
        WorkspaceId = workspace,
        IndexKey = shortKey,
        Name = name,
        NameKey = StoredNameKey.Write(name)
    };
}
