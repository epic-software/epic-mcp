using Epic.Index;
using Epic.Index.Data.Sql.Rows;
using Epic.Index.Data.Sql.StoredFormats;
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
        IQueryable<IndexRow> indexes = db.Indexes;
        IQueryable<IndexFolderRow> folders = db.IndexFolders;
        IQueryable<IndexDocumentRow> documents = db.IndexDocuments;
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
                .Select(row => new IndexEntry(StoredId.Read(row.WorkspaceId), row.IndexKey, row.Title, row.Description)).ToArray(),
            folders.OrderBy(row => row.Name).ThenBy(row => row.FolderId).AsEnumerable()
                .Select(row => new IndexFolder(StoredId.Read(row.FolderId), StoredId.Read(row.WorkspaceId), row.IndexKey, row.Name)).ToArray(),
            documents.OrderBy(row => row.Title).ThenBy(row => row.DocumentId).AsEnumerable()
                .Select(row => new IndexDocument(row.DocumentId, StoredId.Read(row.FolderId), row.Title, row.Description,
                    row.Size, row.OriginalFileName)).ToArray());
    });

    /// <inheritdoc/>
    /// <remarks>The key is looked up under the writer lock, so two writers cannot both find it unused.</remarks>
    public void CreateIndex(KnowledgeIndex index, CancellationToken cancellationToken) => database.Write(db =>
    {
        var workspace = catalog.RequireWorkspace(index.WorkspaceId);
        var shortKey = index.ShortKey;
        if (db.Indexes.Any(row => row.WorkspaceId == workspace && row.IndexKey == shortKey))
        {
            throw new IndexConflictException("An index with that key already exists in this workspace.");
        }

        db.Add(new IndexRow(workspace, shortKey, index.Title, index.Description));
    }, cancellationToken);

    /// <inheritdoc/>
    /// <remarks>
    /// Reads the index row and makes one name lookup, so the writer lock is held for two indexed seeks
    /// however large the index grows. The unique folder name index remains the final guard.
    /// </remarks>
    public Folder CreateFolder(Guid workspaceId, string shortKey, string name) => database.Write(db =>
    {
        var workspace = catalog.RequireWorkspace(workspaceId);
        IndexRow index = db.Indexes.SingleOrDefault(row => row.WorkspaceId == workspace && row.IndexKey == shortKey)
            ?? throw new ArgumentException("Choose an index in this workspace.");
        // The index admits the name and assigns the identity. Its retained folders stay in the database,
        // which answers the uniqueness question with the lookup below.
        Folder folder = new KnowledgeIndex(workspaceId, shortKey, index.Title, index.Description).CreateFolder(name);
        var nameKey = folder.Name.ToUpperInvariant();
        if (db.IndexFolders.Any(row => row.WorkspaceId == workspace && row.IndexKey == shortKey && row.NameKey == nameKey))
        {
            throw new IndexConflictException("The folder name is already in use in this index.");
        }

        db.Add(new IndexFolderRow(folder.Id.ToString("D"), workspace, shortKey, folder.Name, nameKey));
        return folder;
    });
}
