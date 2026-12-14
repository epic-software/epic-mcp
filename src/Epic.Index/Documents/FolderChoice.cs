namespace Epic.Index;

/// <summary>
/// Names the folder a document goes to, in the way its caller knows it.
/// </summary>
public closed record class FolderChoice
{
    private FolderChoice() { }

    /// <summary>
    /// A folder the caller chose by its identity. It must be retained in the index.
    /// </summary>
    /// <param name="FolderId">The identity of the folder.</param>
    public sealed record ById(Guid FolderId) : FolderChoice;

    /// <summary>
    /// A folder the caller names, compared without regard to case.
    /// </summary>
    /// <param name="Name">The folder name.</param>
    /// <param name="MakeWhenMissing">Whether the folder is made with the document when the index has none of that name.</param>
    public sealed record Named(string Name, bool MakeWhenMissing) : FolderChoice;
}
