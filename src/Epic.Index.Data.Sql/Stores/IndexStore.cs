using Epic.Index;
using Epic.Index.Data.Sql.RowMappers;
using Epic.Index.Data.Sql.Rows;
using Epic.Index.Domain;
using Microsoft.EntityFrameworkCore;

namespace Epic.Index.Data.Sql.Stores;

/// <summary>
/// Looks up, lists and stages the indexes of workspaces.
/// </summary>
/// <remarks>Bound to the context of one operation. Not safe for concurrent use.</remarks>
/// <param name="db">The operation-owned context.</param>
internal sealed class IndexStore(IndexDbContext db)
{
    /// <summary>
    /// States that a workspace has no index under the key that a caller gave.
    /// </summary>
    internal const string Unavailable = "Choose an index in this workspace.";

    /// <summary>
    /// Tells whether a workspace has an index under a key.
    /// </summary>
    /// <param name="workspace">The workspace that owns the index.</param>
    /// <param name="shortKey">The workspace-relative index key.</param>
    /// <returns>True when the index is retained.</returns>
    internal bool Exists(Guid workspace, string shortKey) =>
        db.Indexes.Any(row => row.WorkspaceId == workspace && row.IndexKey == shortKey);

    /// <summary>
    /// Tells a read whether a workspace has an index under a key.
    /// </summary>
    /// <param name="workspace">The workspace that owns the index.</param>
    /// <param name="shortKey">The workspace-relative index key.</param>
    /// <param name="cancellationToken">Cancels the query.</param>
    /// <returns>True when the index is retained.</returns>
    internal Task<bool> ExistsAsync(Guid workspace, string shortKey, CancellationToken cancellationToken) =>
        db.Indexes.AnyAsync(row => row.WorkspaceId == workspace && row.IndexKey == shortKey, cancellationToken);

    /// <summary>
    /// Finds the index of a workspace under a key.
    /// </summary>
    /// <param name="workspace">The workspace that owns the index.</param>
    /// <param name="shortKey">The workspace-relative index key.</param>
    /// <returns>The row, or null when the workspace has no such index.</returns>
    internal IndexRow? Find(Guid workspace, string shortKey) =>
        db.Indexes.SingleOrDefault(row => row.WorkspaceId == workspace && row.IndexKey == shortKey);

    /// <summary>
    /// Lists indexes by title.
    /// </summary>
    /// <param name="workspaces">The workspaces to list for, or null for every workspace.</param>
    /// <param name="cancellationToken">Cancels the query.</param>
    /// <returns>The indexes in title order, then key order.</returns>
    internal Task<IndexEntry[]> ListAsync(IReadOnlyCollection<Guid>? workspaces, CancellationToken cancellationToken)
    {
        IQueryable<IndexRow> indexes = db.Indexes;
        if (workspaces is not null)
        {
            Guid[] allowed = workspaces.ToArray();
            indexes = indexes.Where(row => allowed.Contains(row.WorkspaceId));
        }

        return indexes.OrderBy(row => row.Title).ThenBy(row => row.IndexKey)
            .Select(row => new IndexEntry(row.WorkspaceId, row.IndexKey, row.Title, row.Description)).ToArrayAsync(cancellationToken);
    }

    /// <summary>
    /// Stages a new index.
    /// </summary>
    /// <param name="index">The admitted index.</param>
    /// <param name="workspace">The registered workspace that owns it.</param>
    /// <remarks>Call it under the writer lock, after <see cref="Exists"/> said the key is free.</remarks>
    internal void Add(KnowledgeIndex index, Guid workspace) => db.Indexes.Add(CatalogRowMapper.ToRow(index, workspace));
}
