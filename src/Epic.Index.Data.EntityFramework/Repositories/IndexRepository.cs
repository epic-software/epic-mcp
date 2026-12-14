using System.Diagnostics.CodeAnalysis;
using System.Linq.Expressions;
using Epic.Index;
using Epic.Index.Data.EntityFramework.RowMappers;
using Epic.Index.Data.EntityFramework.Rows;
using Epic.Index.Domain;
using Epic.Index.Lists;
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
    // An index as callers see it, the projection of both catalog lists.
    private static readonly Expression<Func<IndexRow, IndexEntry>> s_entry =
        row => new IndexEntry(row.WorkspaceId, row.IndexKey, row.Title, row.Description);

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
    public static Task<IndexEntry[]> ListAsync(IndexDataContext db, IReadOnlyCollection<Guid>? workspaces, CancellationToken cancellationToken) =>
        Permitted(db, workspaces).OrderBy(row => row.Title).ThenBy(row => row.IndexKey).ThenBy(row => row.WorkspaceId)
            .Select(s_entry).ToArrayAsync(cancellationToken);

    /// <summary>
    /// Lists a bounded number of indexes behind a key, over the workspaces an installation may serve, in the order of
    /// their keys as the database compares them.
    /// </summary>
    /// <param name="db">The operation-owned context.</param>
    /// <param name="workspaces">The workspaces to list for, or null for every workspace.</param>
    /// <param name="after">The key the list starts behind, or null to start at the first index.</param>
    /// <param name="count">The most indexes to list, at least 1.</param>
    /// <param name="cancellationToken">Cancels the query.</param>
    /// <returns>The indexes by workspace identity, then by key; fewer than <paramref name="count"/> when the list ends.</returns>
    /// <exception cref="ArgumentOutOfRangeException"><paramref name="count"/> is less than 1.</exception>
    [SuppressMessage("Globalization", "CA1309:Use ordinal string comparison",
        Justification = "The database compares the keys. EF Core translates this overload to a plain > and none that takes a StringComparison.")]
    public static Task<IndexEntry[]> ListAsync(IndexDataContext db, IReadOnlyCollection<Guid>? workspaces, CatalogIndexKey? after, int count,
        CancellationToken cancellationToken)
    {
        ArgumentOutOfRangeException.ThrowIfLessThan(count, 1);
        IQueryable<IndexRow> indexes = Permitted(db, workspaces);
        if (after is { } last)
        {
            Guid lastWorkspace = last.WorkspaceId;
            string lastKey = last.ShortKey;
            // A range on the workspace, the leading column of the key, so a database that does not derive one from an OR
            // still seeks the first index of the page on the key rather than reading every index before it.
            indexes = indexes.Where(row => row.WorkspaceId >= lastWorkspace
                && (row.WorkspaceId > lastWorkspace || string.Compare(row.IndexKey, lastKey) > 0));
        }

        return indexes.OrderBy(row => row.WorkspaceId).ThenBy(row => row.IndexKey).Take(count).Select(s_entry).ToArrayAsync(cancellationToken);
    }

    // The indexes of the workspaces an installation may serve, or of every workspace.
    private static IQueryable<IndexRow> Permitted(IndexDataContext db, IReadOnlyCollection<Guid>? workspaces)
    {
        IQueryable<IndexRow> indexes = db.Indexes;
        if (workspaces is not null)
        {
            Guid[] allowed = [.. workspaces];
            indexes = indexes.Where(row => allowed.Contains(row.WorkspaceId));
        }

        return indexes;
    }

    private IQueryable<IndexEntry> Entries(string shortKey) => db.Indexes
        .Where(row => row.WorkspaceId == workspace && IndexDataContext.SameText(row.IndexKey, shortKey))
        .Select(row => new IndexEntry(row.WorkspaceId, row.IndexKey, row.Title, row.Description));
}
