namespace Epic.Index.Data.Sql.Stores;

/// <summary>
/// Names the folder a document goes to, in the way its caller knows it.
/// </summary>
internal closed record class FolderChoice
{
    private FolderChoice() { }

    /// <summary>
    /// The folder with an ID. The index must hold it.
    /// </summary>
    /// <param name="FolderId">The folder identity.</param>
    internal sealed record ById(Guid FolderId) : FolderChoice;

    /// <summary>
    /// The folder with a name, compared without regard to case.
    /// </summary>
    /// <param name="Name">The folder name.</param>
    /// <param name="MakeWhenMissing">True to make the folder with the document, false to refuse when the index has none with that name.</param>
    internal sealed record Named(string Name, bool MakeWhenMissing) : FolderChoice;
}
