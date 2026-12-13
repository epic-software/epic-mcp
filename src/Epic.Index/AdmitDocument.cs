using Epic.Index.Domain;

namespace Epic.Index;

/// <summary>
/// Asks a storage to hold a document under the ID it has in another storage.
/// </summary>
/// <remarks>
/// A document has one ID in every storage that holds it, because a dossier names its sources by that ID. The folder is
/// named and not identified: each storage keeps folder IDs of its own, and a folder name is unique in an index.
/// </remarks>
/// <param name="Destination">The index that takes the document.</param>
/// <param name="DocumentId">The ID of the document, eight lowercase characters.</param>
/// <param name="Folder">The name of the folder that holds the document. The folder must exist.</param>
/// <param name="FileName">A Windows-safe filename ending in <c>.md</c>.</param>
/// <param name="Title">The document title, or null to use the filename without its extension.</param>
/// <param name="Description">The document description, or null for none.</param>
/// <param name="ContentBase64">The original bytes of the document, base64-encoded.</param>
public sealed record AdmitDocumentCommand(IndexDestination Destination, string DocumentId, string Folder, string FileName, string? Title,
    string? Description, string ContentBase64);

/// <summary>
/// Reports a document that a storage holds under an ID a caller gave.
/// </summary>
/// <param name="Document">The document as the storage holds it, with the folder ID of that storage.</param>
/// <param name="Created">True when this call stored the document; false when the ID already held the same content.</param>
public sealed record AdmitDocumentResult(IndexDocument Document, bool Created);

/// <summary>
/// Carries a validated document with the identity a caller gave it into the transaction adapter.
/// </summary>
/// <remarks>Storage treats the byte array as a request snapshot. Callers must not mutate it during an operation.</remarks>
public sealed record AdmittedCopy
{
    private AdmittedCopy(IndexDestination destination, string folder, MarkdownDocument document, byte[] bytes, string digest)
    {
        Destination = destination;
        Folder = folder;
        Document = document;
        Bytes = bytes;
        Digest = digest;
    }

    /// <summary>
    /// Restricts the transaction to its admitted index.
    /// </summary>
    public IndexDestination Destination { get; }

    /// <summary>
    /// Names the folder that takes the document.
    /// </summary>
    public string Folder { get; }

    /// <summary>
    /// Carries the given identity and the validated metadata.
    /// </summary>
    public MarkdownDocument Document { get; }

    /// <summary>
    /// Preserves the original file bytes, including line endings and a byte order mark.
    /// </summary>
    public byte[] Bytes { get; }

    /// <summary>
    /// Tells the same content from other content under one identity: the SHA-256 digest of the bytes, as uppercase hexadecimal.
    /// </summary>
    public string Digest { get; }

    /// <summary>
    /// Applies the admission rules of an upload to a document that arrives with its identity.
    /// </summary>
    /// <param name="command">The index, the ID, the folder by its name, the filename, the metadata and the content.</param>
    /// <returns>The validated document.</returns>
    /// <exception cref="IndexRuleException">The index, the ID, the folder name, the filename, the metadata or the content is invalid.</exception>
    public static AdmittedCopy Create(AdmitDocumentCommand command)
    {
        ArgumentNullException.ThrowIfNull(command);
        ArgumentNullException.ThrowIfNull(command.Destination);
        if (command.Destination.WorkspaceId == Guid.Empty)
        {
            throw new IndexRuleException("Supply a nonempty workspace identity.");
        }

        IndexRuleException.RequireText(command.Destination.ShortKey, nameof(command.Destination.ShortKey));
        IndexRuleException.RequireText(command.Folder, nameof(command.Folder));
        DocumentId id = IndexDocuments.AdmitId(command.DocumentId);
        IndexRuleException.RequireValue(command.ContentBase64, nameof(command.ContentBase64));
        byte[] bytes = MarkdownContent.DecodeUpload(command.ContentBase64);
        var document = MarkdownDocument.Admit(id, command.FileName, bytes.Length, command.Title, command.Description);
        return new(command.Destination, command.Folder.Trim(), document, bytes, IndexRequestFingerprint.Digest(bytes));
    }
}
