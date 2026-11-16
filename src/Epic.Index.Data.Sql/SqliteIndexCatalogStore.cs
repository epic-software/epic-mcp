using Epic.Index;
using Epic.Index.Domain;
using Epic.Workspace.Contracts;

namespace Epic.Index.Data.Sql;

/// <summary>
/// Persists index destinations and their folders, and lists them for the workspaces this host may serve.
/// </summary>
/// <param name="database">Runs each operation in its own transaction.</param>
/// <param name="catalog">Resolves workspaces and publishes the operator's workspace limit.</param>
internal sealed class SqliteIndexCatalogStore(IndexUnitOfWork database, IWorkspaceCatalogQueryService catalog) : IIndexCatalogStore
{
    /// <inheritdoc/>
    public IndexCatalog Catalog() => database.Read(db =>
    {
        IQueryable<IndexRow> indexes = db.Set<IndexRow>();
        IQueryable<IndexFolderRow> folders = db.Set<IndexFolderRow>();
        IQueryable<IndexDocumentRow> documents = db.Set<IndexDocumentRow>();
        if (catalog.Access.Workspaces is { } permitted)
        {
            // These rows are not read through the catalog, so the operator's workspace limit is applied here.
            string[] allowed = permitted.Select(id => id.ToString("D")).ToArray();
            indexes = indexes.Where(row => allowed.Contains(row.WorkspaceId));
            folders = folders.Where(row => allowed.Contains(row.WorkspaceId));
            documents = documents.Where(row => allowed.Contains(row.WorkspaceId));
        }

        return new IndexCatalog(
            catalog.ListWorkspaces().Select(row => new IndexWorkspace(row.Id, row.Code, row.Name)).ToArray(),
            indexes.OrderBy(row => row.Title).ThenBy(row => row.IndexKey).AsEnumerable()
                .Select(row => new IndexEntry(Guid.Parse(row.WorkspaceId), row.IndexKey, row.Title, row.Description)).ToArray(),
            folders.OrderBy(row => row.Name).ThenBy(row => row.FolderId).AsEnumerable()
                .Select(row => new IndexFolder(Guid.Parse(row.FolderId), Guid.Parse(row.WorkspaceId), row.IndexKey, row.Name)).ToArray(),
            documents.OrderBy(row => row.Title).ThenBy(row => row.DocumentId).AsEnumerable()
                .Select(row => new IndexDocument(row.DocumentId, Guid.Parse(row.FolderId), row.Title, row.Description,
                    row.Size, row.OriginalFileName)).ToArray());
    });

    /// <inheritdoc/>
    public void CreateIndex(KnowledgeIndex index, CancellationToken cancellationToken) => database.Write(db =>
    {
        db.Add(new IndexRow(catalog.RequireWorkspace(index.WorkspaceId), index.ShortKey, index.Title, index.Description));
    }, cancellationToken);

    /// <inheritdoc/>
    /// <remarks>
    /// Reads the index row and makes one name lookup, so the writer lock is held for two indexed seeks
    /// however large the index grows. The unique folder name index remains the final guard.
    /// </remarks>
    public Folder CreateFolder(Guid workspaceId, string shortKey, string name) => database.Write(db =>
    {
        var workspace = catalog.RequireWorkspace(workspaceId);
        IndexRow index = db.Set<IndexRow>().SingleOrDefault(row => row.WorkspaceId == workspace && row.IndexKey == shortKey)
            ?? throw new ArgumentException("Choose an index in this workspace.");
        // The index admits the name and assigns the identity. Its retained folders stay in the database,
        // which answers the uniqueness question with the lookup below.
        Folder folder = new KnowledgeIndex(workspaceId, shortKey, index.Title, index.Description).CreateFolder(name);
        var nameKey = folder.Name.ToUpperInvariant();
        if (db.Set<IndexFolderRow>().Any(row => row.WorkspaceId == workspace && row.IndexKey == shortKey && row.NameKey == nameKey))
        {
            throw new IndexConflictException("The folder name is already in use in this index.");
        }

        db.Add(new IndexFolderRow(folder.Id.ToString("D"), workspace, shortKey, folder.Name, nameKey));
        return folder;
    });
}
