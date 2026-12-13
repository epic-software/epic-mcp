using Epic.Index.Data.Remote.Api;
using Epic.Index.Lists;

namespace Epic.Index.Data.Remote.Operations;

/// <summary>
/// Lists and creates indexes and folders on the host.
/// </summary>
/// <remarks>The host applies every rule and decides what the signed-in person may do.</remarks>
internal sealed class RemoteIndexCatalogs(IndexApi api) : IIndexCatalogs
{
    public Task<IndexCatalog> CatalogAsync(CancellationToken cancellationToken) => CatalogAsync(null, cancellationToken);

    public async Task<IndexCatalog> CatalogAsync(IProgress<IndexListProgress>? progress, CancellationToken cancellationToken)
    {
        IReadOnlyList<IndexCatalogPage> pages = await api.ReadListAsync<IndexCatalogPage>(IndexApiPaths.Catalog,
            static page => page.Workspaces.All(static workspace => workspace is not null) && page.Indexes.All(static index => index is not null),
            static page => new(page.Workspaces.Count + page.Indexes.Count, page.Next), progress, null, cancellationToken).ConfigureAwait(false);
        return new([.. pages.SelectMany(static page => page.Workspaces)], [.. pages.SelectMany(static page => page.Indexes)]);
    }

    public Task<IndexSources> SourcesAsync(Guid workspaceId, string shortKey, CancellationToken cancellationToken) =>
        SourcesAsync(workspaceId, shortKey, null, cancellationToken);

    public async Task<IndexSources> SourcesAsync(Guid workspaceId, string shortKey, IProgress<IndexListProgress>? progress,
        CancellationToken cancellationToken)
    {
        IReadOnlyList<IndexSourcesPage> pages = await api.ReadListAsync<IndexSourcesPage>(IndexApiPaths.Sources(workspaceId, shortKey),
            static page => page.Folders.All(static folder => folder is not null) && page.Documents.All(static document => document is not null),
            static page => new(page.Folders.Count + page.Documents.Count, page.Next), progress, null, cancellationToken).ConfigureAwait(false);
        return new([.. pages.SelectMany(static page => page.Folders)], [.. pages.SelectMany(static page => page.Documents)]);
    }

    public Task<IndexEntry> CreateIndexAsync(Guid workspaceId, string shortKey, string title, string description,
        CancellationToken cancellationToken) =>
        api.WriteAsync<CreateIndexBody, IndexEntry>(HttpMethod.Post, IndexApiPaths.Indexes(workspaceId),
            new(shortKey, title, description), IndexApiCall.Create, static _ => true, cancellationToken);

    public Task<IndexFolder> CreateFolderAsync(Guid workspaceId, string shortKey, string name, CancellationToken cancellationToken) =>
        api.WriteAsync<CreateFolderBody, IndexFolder>(HttpMethod.Post, IndexApiPaths.Folders(workspaceId, shortKey),
            new(name), IndexApiCall.Create, static _ => true, cancellationToken);
}
