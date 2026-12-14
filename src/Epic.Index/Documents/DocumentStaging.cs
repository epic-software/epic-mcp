namespace Epic.Index;

/// <summary>
/// Says what became of a document that a caller wants to store.
/// </summary>
/// <remarks>
/// Each caller turns a refusal into the answer of its own contract, and decides what a document that is there already
/// means: the same document for a copy that keeps its ID, and a collision for an ID that was made for this upload.
/// </remarks>
public closed record class DocumentStaging
{
    private DocumentStaging() { }

    /// <summary>
    /// The document and its bytes commit with the write of the caller.
    /// </summary>
    /// <param name="Document">The document as the index will hold it.</param>
    public sealed record Staged(IndexDocument Document) : DocumentStaging;

    /// <summary>
    /// The index holds the same bytes under the same ID. Nothing was staged.
    /// </summary>
    /// <param name="Document">The document as the index holds it.</param>
    public sealed record AlreadyThere(IndexDocument Document) : DocumentStaging;

    /// <summary>
    /// A rule keeps the document out. Nothing was staged.
    /// </summary>
    /// <param name="Reason">The rule.</param>
    public sealed record Refused(DocumentRefusal Reason) : DocumentStaging;
}
