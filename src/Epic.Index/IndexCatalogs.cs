using Epic.Index.Domain;

namespace Epic.Index;

/// <summary>
/// Admits catalog metadata without depending on uploads or dossier persistence.
/// </summary>
public sealed class IndexCatalogs(IIndexCatalogStore store)
{
    /// <summary>
    /// Lists the workspaces and their Index contents.
    /// </summary>
    public IndexCatalog Catalog() => store.Catalog();

    /// <summary>
    /// Admits the index metadata before storing it.
    /// </summary>
    public IndexEntry CreateIndex(Guid workspaceId, string shortKey, string title, string description, CancellationToken cancellationToken)
    {
        var index = new KnowledgeIndex(workspaceId, shortKey, title, description);
        store.CreateIndex(index, cancellationToken);
        return new(workspaceId, index.ShortKey, index.Title, index.Description);
    }

    /// <summary>
    /// Validates the index and folder names before storing the folder.
    /// </summary>
    public IndexFolder CreateFolder(Guid workspaceId, string shortKey, string name)
    {
        Folder folder = store.CreateFolder(workspaceId, shortKey, name);
        return new(folder.Id, workspaceId, shortKey, folder.Name);
    }

}
