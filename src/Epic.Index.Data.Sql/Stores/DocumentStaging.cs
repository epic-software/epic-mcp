namespace Epic.Index.Data.Sql.Stores;

/// <summary>
/// Says what became of a document that a caller wants to store.
/// </summary>
/// <remarks>
/// Each caller turns a refusal into the answer of its own contract, and decides what a document that is there already
/// means: the same document for a copy that keeps its ID, and a collision for an ID that was made for this upload.
/// </remarks>
internal closed record class DocumentStaging
{
    private DocumentStaging() { }

    /// <summary>
    /// The document and its bytes commit with the transaction of the caller.
    /// </summary>
    /// <param name="Document">The document as the index will hold it.</param>
    /// <param name="FolderMade">Whether its folder is made with it.</param>
    internal sealed record Staged(IndexDocument Document, bool FolderMade) : DocumentStaging;

    /// <summary>
    /// The index holds the same bytes under the same ID. Nothing was staged.
    /// </summary>
    /// <param name="Document">The document as the index holds it.</param>
    internal sealed record AlreadyThere(IndexDocument Document) : DocumentStaging;

    /// <summary>
    /// A rule keeps the document out. The caller must not commit: a folder may be staged.
    /// </summary>
    /// <param name="Reason">The rule.</param>
    internal sealed record Refused(DocumentRefusal Reason) : DocumentStaging;
}

/// <summary>
/// Names the rule that keeps a document out of an index.
/// </summary>
internal enum DocumentRefusal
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
