using Epic.Index;
using Epic.Index.Data.EntityFramework.RowMappers;
using Epic.Index.Domain;
using Microsoft.EntityFrameworkCore;

namespace Epic.Index.Data.EntityFramework.Repositories;

/// <summary>
/// Looks up, lists and stages the indexes of one workspace.
/// </summary>
/// <remarks>Bound to the context of one operation. Not safe for concurrent use.</remarks>
/// <param name="db">The operation-owned context.</param>
/// <param name="workspace">The workspace every query is bound to.</param>
public sealed class IndexRepository(IndexDataContext db, Guid workspace) : IIndexRepository
{
    /// <inheritdoc/>
    public Task<IndexEntry?> FindAsync(string shortKey, CancellationToken cancellationToken) =>
        Entries(shortKey).SingleOrDefaultAsync(cancellationToken);

    /// <summary>
    /// Finds the index under a key, for a caller that holds a synchronous write.
    /// </summary>
    /// <param name="shortKey">The workspace-relative index key.</param>
    /// <returns>The index as it is retained, or null when the workspace has none under that key.</returns>
    public IndexEntry? Find(string shortKey) => Entries(shortKey).SingleOrDefault();

    /// <inheritdoc/>
    public void Add(KnowledgeIndex index)
    {
        ArgumentNullException.ThrowIfNull(index);
        db.Indexes.Add(CatalogRowMapper.ToRow(index, workspace));
    }

    /// <summary>
    /// Lists indexes by title, over the workspaces an installation may serve.
    /// </summary>
    /// <param name="db">The operation-owned context.</param>
    /// <param name="workspaces">The workspaces to list for, or null for every workspace.</param>
    /// <param name="cancellationToken">Cancels the query.</param>
    /// <returns>The indexes in title order, then key order.</returns>
    public static Task<IndexEntry[]> ListAsync(IndexDataContext db, IReadOnlyCollection<Guid>? workspaces, CancellationToken cancellationToken)
    {
        IQueryable<Rows.IndexRow> indexes = db.Indexes;
        if (workspaces is not null)
        {
            Guid[] allowed = [.. workspaces];
            indexes = indexes.Where(row => allowed.Contains(row.WorkspaceId));
        }

        return indexes.OrderBy(row => row.Title).ThenBy(row => row.IndexKey).ThenBy(row => row.WorkspaceId)
            .Select(row => new IndexEntry(row.WorkspaceId, row.IndexKey, row.Title, row.Description)).ToArrayAsync(cancellationToken);
    }

    private IQueryable<IndexEntry> Entries(string shortKey) => db.Indexes
        .Where(row => row.WorkspaceId == workspace && IndexDataContext.SameText(row.IndexKey, shortKey))
        .Select(row => new IndexEntry(row.WorkspaceId, row.IndexKey, row.Title, row.Description));
}
