using Epic.Index;
using Epic.Index.Data.Sql.Rows;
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
    public IndexCatalog Catalog() => database.Read(session =>
    {
        // These rows are not read through the catalog, so the operator's workspace limit is applied here.
        IReadOnlyCollection<Guid>? permitted = catalog.Access.Workspaces;
        return new IndexCatalog(
            catalog.ListWorkspaces().Select(row => new IndexWorkspace(row.Id, row.Code, row.Name)).ToArray(),
            session.Indexes.List(permitted),
            session.Folders.List(permitted),
            session.Documents.List(permitted));
    });

    /// <inheritdoc/>
    /// <remarks>The key is looked up under the writer lock, so two writers cannot both find it unused.</remarks>
    public void CreateIndex(KnowledgeIndex index, CancellationToken cancellationToken) => database.Write(session =>
    {
        Guid workspace = catalog.RequireWorkspace(index.WorkspaceId);
        if (session.Indexes.Exists(workspace, index.ShortKey))
        {
            throw new IndexConflictException("An index with that key already exists in this workspace.");
        }

        session.Indexes.Add(index, workspace);
    }, cancellationToken);

    /// <inheritdoc/>
    /// <remarks>
    /// Reads the index row and makes one name lookup, so the writer lock is held for two indexed seeks
    /// however large the index grows. The unique folder name index remains the final guard.
    /// </remarks>
    public Folder CreateFolder(Guid workspaceId, string shortKey, string name) => database.Write(session =>
    {
        Guid workspace = catalog.RequireWorkspace(workspaceId);
        IndexRow index = session.Indexes.Find(workspace, shortKey)
            ?? throw new ArgumentException("Choose an index in this workspace.");
        // The index admits the name and assigns the identity. Its retained folders stay in the database,
        // which answers the uniqueness question with the lookup below.
        Folder folder = new KnowledgeIndex(workspaceId, shortKey, index.Title, index.Description).CreateFolder(name);
        if (session.Folders.IsNameUsed(workspace, shortKey, folder.Name))
        {
            throw new IndexConflictException("The folder name is already in use in this index.");
        }

        session.Folders.Add(folder, workspace, shortKey);
        return folder;
    });
}
