using Epic.Index.Domain;

namespace Epic.Index.Lists;

/// <summary>
/// Reads the lists of the indexes one page at a time, for a host that answers a list in pages.
/// </summary>
/// <remarks>
/// <para>
/// <see cref="IndexListPages"/> cuts a page from reads of the storage that return the entries behind a key. So a page
/// costs what it holds, and not what its list holds.
/// </para>
/// <para>
/// The entries of the pages follow the order of the keys of the storage. That is not the order in which
/// <see cref="IIndexCatalogs"/> and <see cref="IIndexDossiers"/> give a whole list, so who reads the pages sorts the
/// joined list.
/// </para>
/// <para>
/// A page of the sources or of the dossiers of an index is read in one unit of the storage, after the index was
/// found there. A page of the catalog is not: the catalog reader of the storage reads the indexes and the workspaces
/// apart, so they are not one snapshot. The workspaces are read after the indexes and nothing is removed, so every
/// index that was listed has its workspace in the list. The pages of one list are separate reads in every case.
/// </para>
/// </remarks>
/// <param name="work">Runs a read on the indexes of one workspace.</param>
/// <param name="catalog">Reads the indexes and the workspaces the caller may see.</param>
/// <param name="actor">Names the account of the caller, when the composing process knows one.</param>
public sealed class IndexPagedLists(IIndexUnitOfWork work, IIndexCatalogReader catalog, IIndexActor? actor = null)
{
    /// <summary>
    /// Reads one page of the indexes and their workspaces.
    /// </summary>
    /// <param name="request">The size and the start of the page.</param>
    /// <param name="cancellationToken">Cancels the read.</param>
    /// <returns>The page: indexes first, workspaces after the last index.</returns>
    /// <exception cref="IndexRuleException">The cursor of the request is not one of this list.</exception>
    public Task<IndexCatalogPage> CatalogAsync(IndexPageRequest request, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(request);
        return IndexListPages.CutAsync(catalog.IndexesAsync, catalog.WorkspacesAsync, request, cancellationToken);
    }

    /// <summary>
    /// Reads one page of the documents and the folders of one index.
    /// </summary>
    /// <param name="workspaceId">The registered workspace that owns the index.</param>
    /// <param name="shortKey">The workspace-relative index key.</param>
    /// <param name="request">The size and the start of the page.</param>
    /// <param name="cancellationToken">Cancels the read.</param>
    /// <returns>The page: documents first, folders after the last document.</returns>
    /// <exception cref="IndexNotFoundException">The workspace holds no index under the key.</exception>
    /// <exception cref="IndexRuleException">The cursor of the request is not one of this list.</exception>
    public Task<IndexSourcesPage> SourcesAsync(Guid workspaceId, string shortKey, IndexPageRequest request,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(request);
        return work.ReadAsync(ScopeOf(workspaceId), async session =>
        {
            IndexEntry index = await IndexCatalogs.RequireAsync(session, shortKey, cancellationToken).ConfigureAwait(false);
            return await IndexListPages.CutAsync(
                (after, count, cancel) => session.Documents.ListAsync(index.ShortKey, after, count, cancel),
                (after, count, cancel) => session.Folders.ListAsync(index.ShortKey, after, count, cancel),
                request, cancellationToken).ConfigureAwait(false);
        }, cancellationToken);
    }

    /// <summary>
    /// Reads one page of the dossiers of one index.
    /// </summary>
    /// <param name="workspaceId">The registered workspace that owns the index.</param>
    /// <param name="shortKey">The workspace-relative index key.</param>
    /// <param name="request">The size and the start of the page.</param>
    /// <param name="cancellationToken">Cancels the read.</param>
    /// <returns>The page, with the current head of each dossier.</returns>
    /// <exception cref="IndexNotFoundException">The workspace holds no index under the key.</exception>
    /// <exception cref="IndexRuleException">The cursor of the request is not one of this list.</exception>
    public Task<IndexDossiersPage> DossiersAsync(Guid workspaceId, string shortKey, IndexPageRequest request,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(request);
        return work.ReadAsync(ScopeOf(workspaceId), async session =>
        {
            IndexEntry index = await IndexCatalogs.RequireAsync(session, shortKey, cancellationToken).ConfigureAwait(false);
            return await IndexListPages.CutAsync(
                (after, count, cancel) => session.Dossiers.ListHeadsAsync(index.ShortKey, after, count, cancel),
                request, cancellationToken).ConfigureAwait(false);
        }, cancellationToken);
    }

    // The scope of a unit of work: the workspace, and the account of the caller.
    private IndexScope ScopeOf(Guid workspaceId) => new(workspaceId, actor?.Current);
}
