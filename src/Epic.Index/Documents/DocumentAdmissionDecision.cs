namespace Epic.Index;

/// <summary>
/// Says what the rules of an index decide for a document, before anything is staged.
/// </summary>
public closed record class DocumentAdmissionDecision
{
    private DocumentAdmissionDecision() { }

    /// <summary>
    /// The document may be stored.
    /// </summary>
    /// <param name="Index">The index that gets it.</param>
    /// <param name="FolderId">The retained folder that gets it, or null when the named folder is made with it.</param>
    public sealed record Admit(IndexEntry Index, Guid? FolderId) : DocumentAdmissionDecision;

    /// <summary>
    /// The index holds the same bytes under the same ID.
    /// </summary>
    /// <param name="Document">The document as the index holds it.</param>
    public sealed record AlreadyThere(IndexDocument Document) : DocumentAdmissionDecision;

    /// <summary>
    /// A rule keeps the document out.
    /// </summary>
    /// <param name="Reason">The rule.</param>
    public sealed record Refused(DocumentRefusal Reason) : DocumentAdmissionDecision;
}
