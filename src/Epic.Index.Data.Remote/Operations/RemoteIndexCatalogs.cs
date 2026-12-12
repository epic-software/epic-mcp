using Epic.Index.Data.Remote.Api;

namespace Epic.Index.Data.Remote.Operations;

/// <summary>
/// Lists and creates indexes and folders on the host.
/// </summary>
/// <remarks>The host applies every rule and decides what the signed-in person may do.</remarks>
internal sealed class RemoteIndexCatalogs(IndexApi api) : IIndexCatalogs
{
    public Task<IndexCatalog> CatalogAsync(CancellationToken cancellationToken) =>
        api.ReadAsync<IndexCatalog>(IndexApiPaths.Catalog,
            static catalog => catalog.Workspaces.All(static workspace => workspace is not null)
                && catalog.Indexes.All(static index => index is not null),
            cancellationToken);

    public Task<IndexSources> SourcesAsync(Guid workspaceId, string shortKey, CancellationToken cancellationToken) =>
        api.ReadAsync<IndexSources>(IndexApiPaths.Sources(workspaceId, shortKey),
            static sources => sources.Folders.All(static folder => folder is not null)
                && sources.Documents.All(static document => document is not null),
            cancellationToken);

    public Task<IndexEntry> CreateIndexAsync(Guid workspaceId, string shortKey, string title, string description,
        CancellationToken cancellationToken) =>
        api.WriteAsync<CreateIndexBody, IndexEntry>(HttpMethod.Post, IndexApiPaths.Indexes(workspaceId),
            new(shortKey, title, description), IndexApiCall.Create, static _ => true, cancellationToken);

    public Task<IndexFolder> CreateFolderAsync(Guid workspaceId, string shortKey, string name, CancellationToken cancellationToken) =>
        api.WriteAsync<CreateFolderBody, IndexFolder>(HttpMethod.Post, IndexApiPaths.Folders(workspaceId, shortKey),
            new(name), IndexApiCall.Create, static _ => true, cancellationToken);
}
