namespace Epic.Index;

/// <summary>
/// Gives the repositories of one unit of work, all bound to its workspace and its transaction.
/// </summary>
/// <remarks>Belongs to the unit that made it and ends with it. Not safe for concurrent use.</remarks>
public interface IIndexSession : IIndexReadSession
{
    /// <summary>
    /// The indexes of the workspace.
    /// </summary>
    new IIndexRepository Indexes { get; }

    /// <summary>
    /// The folders of the indexes of the workspace.
    /// </summary>
    new IIndexFolderRepository Folders { get; }

    /// <summary>
    /// The documents of the indexes of the workspace, with the receipts of their uploads.
    /// </summary>
    new IIndexDocumentRepository Documents { get; }

    /// <summary>
    /// The dossiers of the workspace, with their revisions, pages and statements.
    /// </summary>
    new IDossierRepository Dossiers { get; }

    // Both views share the same repositories so a write makes its decisions within its own transaction.
    IIndexQueries IIndexReadSession.Indexes => Indexes;

    IIndexFolderQueries IIndexReadSession.Folders => Folders;

    IIndexDocumentQueries IIndexReadSession.Documents => Documents;

    IDossierQueries IIndexReadSession.Dossiers => Dossiers;
}

/// <summary>
/// Exposes only queries for the lifetime of a single workspace snapshot.
/// </summary>
public interface IIndexReadSession
{
    /// <summary>
    /// The indexes of the workspace.
    /// </summary>
    IIndexQueries Indexes { get; }

    /// <summary>
    /// The folders of the indexes of the workspace.
    /// </summary>
    IIndexFolderQueries Folders { get; }

    /// <summary>
    /// The documents of the indexes of the workspace, with the receipts of their uploads.
    /// </summary>
    IIndexDocumentQueries Documents { get; }

    /// <summary>
    /// The dossiers of the workspace, with their revisions, pages and statements.
    /// </summary>
    IDossierQueries Dossiers { get; }
}
