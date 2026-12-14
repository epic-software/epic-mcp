using Epic.Index;

namespace Epic.Index.Data.EntityFramework.Repositories;

/// <summary>
/// Binds the repositories of one unit of work to its context and its workspace.
/// </summary>
/// <remarks>Belongs to the operation that made it. Not safe for concurrent use.</remarks>
/// <param name="db">The operation-owned context.</param>
/// <param name="workspace">The workspace that the storage serves for this unit.</param>
/// <param name="actor">The account that makes the writes of this unit, or null when the host knows none.</param>
public sealed class IndexSession(IndexDataContext db, Guid workspace, string? actor) : IIndexSession
{
    private IndexRepository? _indexes;
    private FolderRepository? _folders;
    private DocumentRepository? _documents;
    private DossierRepository? _dossiers;

    /// <inheritdoc/>
    public IIndexRepository Indexes => _indexes ??= new(db, workspace);

    /// <inheritdoc/>
    public IIndexFolderRepository Folders => _folders ??= new(db, workspace);

    /// <inheritdoc/>
    public IIndexDocumentRepository Documents => _documents ??= new(db, workspace, actor);

    /// <inheritdoc/>
    public IDossierRepository Dossiers => _dossiers ??= new(db, workspace, actor);
}
