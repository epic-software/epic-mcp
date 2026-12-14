using Epic.Index.Domain;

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
    public sealed record Admit(IndexEntry Index, Guid? FolderId) : DocumentAdmissionDecision
    {
        /// <summary>
        /// Stages the admitted file and its optional new folder together. The caller owns the receipt and commit.
        /// </summary>
        public IndexDocument Stage(IIndexFolderRepository folders, IIndexDocumentRepository documents, FolderChoice choice,
            MarkdownDocument document, string digest, ReadOnlyMemory<byte> bytes)
        {
            ArgumentNullException.ThrowIfNull(folders);
            ArgumentNullException.ThrowIfNull(documents);
            Guid destination;
            if (FolderId is { } retained)
            {
                destination = retained;
            }
            else if (choice is FolderChoice.Named { MakeWhenMissing: true } named)
            {
                var added = Folder.Admit(named.Name);
                folders.Add(Index.ShortKey, added);
                destination = added.Id;
            }
            else
            {
                throw new InvalidOperationException("The document needs an admitted folder.");
            }

            return documents.Add(Index.ShortKey, destination, document, digest, bytes);
        }
    }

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
