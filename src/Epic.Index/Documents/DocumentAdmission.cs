namespace Epic.Index;

/// <summary>
/// Decides whether an index lets a document in, from what its storage retains.
/// </summary>
/// <remarks>
/// Every way to store a document is decided here: an upload, a typed request, a copy under the ID it has elsewhere,
/// and a source of a dossier. The decision reads no storage, so every storage decides alike.
/// </remarks>
public static class DocumentAdmission
{
    /// <summary>
    /// States that an index holds no document under the given identity.
    /// </summary>
    public const string Unavailable = "The document is unavailable in this index.";

    /// <summary>
    /// States that a folder already holds another document under the filename.
    /// </summary>
    public const string FileNameTaken = "A document with that filename already exists in this folder.";

    /// <summary>
    /// States that an index has no folder under the identity a caller chose.
    /// </summary>
    public const string FolderUnavailable = "Choose a folder in this index.";

    /// <summary>
    /// Applies the rules of an index to a document.
    /// </summary>
    /// <param name="facts">What the storage retains.</param>
    /// <param name="digest">The SHA-256 digest of the bytes of the new document, as uppercase hexadecimal.</param>
    /// <param name="folder">The folder, in the way the caller names it.</param>
    /// <returns>That the document may be stored, that the index holds it already, or the rule that keeps it out.</returns>
    /// <remarks>
    /// The identity is judged before the folder and the filename. A document does not change, so the same ID with the
    /// same digest is the same document, whatever folder and filename a repeat names, and it must not clash with its
    /// own filename.
    /// </remarks>
    public static DocumentAdmissionDecision Decide(DocumentAdmissionFacts facts, string digest, FolderChoice folder)
    {
        ArgumentNullException.ThrowIfNull(facts);
        ArgumentNullException.ThrowIfNull(folder);
        if (facts.Index is not { } index)
        {
            return new DocumentAdmissionDecision.Refused(DocumentRefusal.IndexMissing);
        }

        if (facts.Retained is { } retained)
        {
            return string.Equals(retained.Digest, digest, StringComparison.Ordinal)
                ? new DocumentAdmissionDecision.AlreadyThere(retained.Document)
                : new DocumentAdmissionDecision.Refused(DocumentRefusal.IdentityUsed);
        }

        if (facts.FolderId is not { } folderId)
        {
            return folder is FolderChoice.Named { MakeWhenMissing: true }
                ? new DocumentAdmissionDecision.Admit(index, FolderId: null)
                : new DocumentAdmissionDecision.Refused(DocumentRefusal.FolderMissing);
        }

        return facts.FileNameTaken
            ? new DocumentAdmissionDecision.Refused(DocumentRefusal.FileNameTaken)
            : new DocumentAdmissionDecision.Admit(index, folderId);
    }

    /// <summary>
    /// Gives the refusal of an upload for the rule that keeps its document out.
    /// </summary>
    /// <param name="reason">The rule.</param>
    /// <returns>The refusal.</returns>
    public static UploadRejection ToUploadRejection(DocumentRefusal reason) => reason switch
    {
        DocumentRefusal.IdentityUsed => new UploadRejection.IdentityCollision(),
        DocumentRefusal.IndexMissing => new UploadRejection.DestinationMissing(IndexFailures.IndexUnavailable),
        DocumentRefusal.FolderMissing => new UploadRejection.DestinationMissing(FolderUnavailable),
        DocumentRefusal.FileNameTaken => new UploadRejection.Conflict(FileNameTaken),
        _ => throw new InvalidOperationException($"The refusal {reason} has no answer for an upload.")
    };
}
