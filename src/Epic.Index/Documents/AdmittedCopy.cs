using Epic.Index.Domain;

namespace Epic.Index;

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
