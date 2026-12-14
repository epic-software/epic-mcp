using Epic.Index;
using Epic.Index.Lists;

namespace Epic.UnitTests.IndexPaging;

/// <summary>
/// Keeps the indexes and the workspaces that a host may serve in memory behind the catalog reader of the storage, and
/// notes the token of every paged read.
/// </summary>
/// <remarks>
/// The paged reads answer in the order of the keys: the indexes by <see cref="Guid.CompareTo(Guid)"/> of their workspace
/// and then by an ordinal comparison of their short key, the workspaces by <see cref="Guid.CompareTo(Guid)"/>. The whole
/// catalog is read by no tested path, so that read refuses.
/// </remarks>
/// <param name="workspaces">The workspaces, in any order.</param>
/// <param name="indexes">The indexes, in any order.</param>
internal sealed class MemoryCatalogReader(IReadOnlyList<IndexWorkspace> workspaces, IReadOnlyList<IndexEntry> indexes) : IIndexCatalogReader
{
    /// <summary>
    /// Gets the tokens that the paged reads were given, in the order they came.
    /// </summary>
    internal List<CancellationToken> Tokens { get; } = [];

    /// <inheritdoc/>
    public Task<IndexCatalog> CatalogAsync(CancellationToken cancellationToken) =>
        throw new InvalidOperationException("No tested path reads the whole catalog.");

    /// <inheritdoc/>
    public Task<IReadOnlyList<IndexEntry>> IndexesAsync(CatalogIndexKey? after, int count, CancellationToken cancellationToken)
    {
        ArgumentOutOfRangeException.ThrowIfLessThan(count, 1);
        Tokens.Add(cancellationToken);
        return Task.FromResult<IReadOnlyList<IndexEntry>>([.. indexes
            .Where(index => after is not { } last || index.WorkspaceId.CompareTo(last.WorkspaceId) > 0
                || (index.WorkspaceId == last.WorkspaceId && string.CompareOrdinal(index.ShortKey, last.ShortKey) > 0))
            .OrderBy(static index => index.WorkspaceId)
            .ThenBy(static index => index.ShortKey, StringComparer.Ordinal)
            .Take(count)]);
    }

    /// <inheritdoc/>
    public Task<IReadOnlyList<IndexWorkspace>> WorkspacesAsync(Guid? after, int count, CancellationToken cancellationToken)
    {
        ArgumentOutOfRangeException.ThrowIfLessThan(count, 1);
        Tokens.Add(cancellationToken);
        return Task.FromResult<IReadOnlyList<IndexWorkspace>>([.. workspaces
            .Where(workspace => after is not { } last || workspace.Id.CompareTo(last) > 0)
            .OrderBy(static workspace => workspace.Id)
            .Take(count)]);
    }
}
