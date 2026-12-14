namespace Epic.Index;

/// <summary>
/// Names the rule that keeps a document out of an index.
/// </summary>
public enum DocumentRefusal
{
    /// <summary>
    /// The workspace has no such index.
    /// </summary>
    IndexMissing,

    /// <summary>
    /// The index has no such folder.
    /// </summary>
    FolderMissing,

    /// <summary>
    /// The ID holds other content.
    /// </summary>
    IdentityUsed,

    /// <summary>
    /// The folder holds another document under the filename.
    /// </summary>
    FileNameTaken
}
