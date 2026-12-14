namespace Epic.Index;

/// <summary>
/// Gives the repositories of one unit of work, all bound to its workspace and its transaction.
/// </summary>
/// <remarks>Belongs to the unit that made it and ends with it. Not safe for concurrent use.</remarks>
public interface IIndexSession
{
    /// <summary>
    /// The indexes of the workspace.
    /// </summary>
    IIndexRepository Indexes { get; }

    /// <summary>
    /// The folders of the indexes of the workspace.
    /// </summary>
    IIndexFolderRepository Folders { get; }

    /// <summary>
    /// The documents of the indexes of the workspace, with the receipts of their uploads.
    /// </summary>
    IIndexDocumentRepository Documents { get; }

    /// <summary>
    /// The dossiers of the workspace, with their revisions, pages and statements.
    /// </summary>
    IDossierRepository Dossiers { get; }
}
