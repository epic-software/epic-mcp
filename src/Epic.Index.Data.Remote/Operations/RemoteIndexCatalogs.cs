using Epic.Index.Data.Remote.Api;
using Epic.Index.Lists;

namespace Epic.Index.Data.Remote.Operations;

/// <summary>
/// Lists and creates indexes and folders on the host.
/// </summary>
/// <remarks>
/// The host applies every rule and decides what the signed-in person may do. What it answers must be of the workspace
/// and the index that the request named, compared as local storage compares them: the key of an index and the name of
/// a folder character for character.
/// </remarks>
internal sealed class RemoteIndexCatalogs(IndexApi api) : IIndexCatalogs
{
    public Task<IndexCatalog> CatalogAsync(CancellationToken cancellationToken) => CatalogAsync(null, cancellationToken);

    public async Task<IndexCatalog> CatalogAsync(IProgress<IndexListProgress>? progress, CancellationToken cancellationToken)
    {
        IReadOnlyList<IndexCatalogPage> pages = await api.ReadListAsync<IndexCatalogPage>(IndexApiPaths.Catalog,
            static page => page.Workspaces.All(static workspace => workspace is not null) && page.Indexes.All(static index => index is not null),
            // The request names no workspace and no index, so the answer is held to none.
            static _ => true,
            static page => new(page.Workspaces.Count + page.Indexes.Count, page.Next), progress, null, cancellationToken).ConfigureAwait(false);
        return new(
            [.. pages.SelectMany(static page => page.Workspaces).OrderBy(static row => row.Name, StringComparer.Ordinal).ThenBy(static row => row.Id)],
            [.. pages.SelectMany(static page => page.Indexes).OrderBy(static row => row.Title, StringComparer.Ordinal)
                .ThenBy(static row => row.ShortKey, StringComparer.Ordinal).ThenBy(static row => row.WorkspaceId)]);
    }

    public Task<IndexSources> SourcesAsync(Guid workspaceId, string shortKey, CancellationToken cancellationToken) =>
        SourcesAsync(workspaceId, shortKey, null, cancellationToken);

    public async Task<IndexSources> SourcesAsync(Guid workspaceId, string shortKey, IProgress<IndexListProgress>? progress,
        CancellationToken cancellationToken)
    {
        IReadOnlyList<IndexSourcesPage> pages = await api.ReadListAsync<IndexSourcesPage>(IndexApiPaths.Sources(workspaceId, shortKey),
            DocumentAnswers.IsComplete,
            page => page.Folders.All(folder => folder.WorkspaceId == workspaceId && folder.IndexKey == shortKey),
            static page => new(page.Folders.Count + page.Documents.Count, page.Next), progress, null, cancellationToken).ConfigureAwait(false);
        var sources = new IndexSources(
            [.. pages.SelectMany(static page => page.Folders).OrderBy(static row => row.Name, StringComparer.Ordinal).ThenBy(static row => row.Id)],
            [.. pages.SelectMany(static page => page.Documents).OrderBy(static row => row.Title, StringComparer.Ordinal)
                .ThenBy(static row => row.Id, StringComparer.Ordinal)]);
        // A document names its folder and no index, and a host sends the documents before the folders. So only the
        // joined pages tell whether a document is of this index.
        HashSet<Guid> folders = [.. sources.Folders.Select(static folder => folder.Id)];
        return sources.Documents.All(document => folders.Contains(document.FolderId))
            ? sources
            : throw IndexApi.Unrelated(IndexApiCall.Read, "The host listed a document in a folder that it does not list for this index.");
    }

    public Task<IndexEntry> CreateIndexAsync(Guid workspaceId, string shortKey, string title, string description,
        CancellationToken cancellationToken) =>
        api.WriteAsync<CreateIndexBody, IndexEntry>(HttpMethod.Post, IndexApiPaths.Indexes(workspaceId),
            new(shortKey, title, description), IndexApiCall.Create, static _ => true,
            index => index.WorkspaceId == workspaceId && index.ShortKey == shortKey, cancellationToken);

    public Task<IndexFolder> CreateFolderAsync(Guid workspaceId, string shortKey, string name, CancellationToken cancellationToken) =>
        api.WriteAsync<CreateFolderBody, IndexFolder>(HttpMethod.Post, IndexApiPaths.Folders(workspaceId, shortKey),
            new(name), IndexApiCall.Create, static _ => true,
            folder => folder.WorkspaceId == workspaceId && folder.IndexKey == shortKey && folder.Name == name, cancellationToken);
}
