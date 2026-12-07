using System.ComponentModel;
using System.Security.Cryptography;
using System.Text.Json;
using Epic.Index.Domain;

namespace Epic.Index;

/// <summary>
/// Names an index without relying on an ambient workspace.
/// </summary>
/// <param name="WorkspaceId">ID of the workspace that owns the index.</param>
/// <param name="ShortKey">Key of the index within its workspace.</param>
public sealed record IndexDestination(Guid WorkspaceId, string ShortKey);

/// <summary>
/// Retains one operation identity for all retries of the same upload intent.
/// </summary>
/// <remarks>
/// The content is given once: as base64 bytes, which the app sends with the original bytes of a file, or as text,
/// which a model sends and which is stored as UTF-8 without a byte order mark. Both pass the same admission rules.
/// </remarks>
public sealed record UploadCommand(Guid UploadId, IndexDestination Destination, Guid FolderId, string FileName,
    string? ContentBase64, string? Title, string? Description, string? ContentText = null);

/// <summary>
/// Carries validated upload data and application-owned request equality into the transaction adapter.
/// </summary>
/// <remarks>Storage treats the byte array as a request snapshot. Callers must not mutate it during an operation.</remarks>
public sealed record AdmittedUpload
{
    private AdmittedUpload(UploadCommand command, MarkdownDocument document, byte[] bytes, string digest, string requestHash)
    {
        UploadId = command.UploadId;
        Destination = command.Destination;
        FolderId = command.FolderId;
        Document = document;
        Bytes = bytes;
        Digest = digest;
        RequestHash = requestHash;
    }

    /// <summary>
    /// Preserves the caller's reconciliation identity.
    /// </summary>
    public Guid UploadId { get; }
    /// <summary>
    /// Restricts the transaction to its admitted index.
    /// </summary>
    public IndexDestination Destination { get; }
    /// <summary>
    /// Restricts filename uniqueness to the chosen folder.
    /// </summary>
    public Guid FolderId { get; }
    /// <summary>
    /// Carries the candidate identity and validated metadata.
    /// </summary>
    public MarkdownDocument Document { get; private init; }
    /// <summary>
    /// Preserves the original file bytes, including line endings and BOM.
    /// </summary>
    public byte[] Bytes { get; }
    /// <summary>
    /// Allows retained payload integrity checks independently of request equality.
    /// </summary>
    public string Digest { get; }
    /// <summary>
    /// Excludes generated document identities so collision retries keep the same intent.
    /// </summary>
    public string RequestHash { get; }

    /// <summary>
    /// Defines upload equality once, before a storage adapter handles atomicity.
    /// </summary>
    public static AdmittedUpload Create(UploadCommand command, DocumentId candidateId)
    {
        ArgumentNullException.ThrowIfNull(command);
        ArgumentNullException.ThrowIfNull(command.Destination);
        if (command.UploadId == Guid.Empty || command.Destination.WorkspaceId == Guid.Empty || command.FolderId == Guid.Empty)
        {
            throw new ArgumentException("Supply nonempty upload, workspace and folder identities.", nameof(command));
        }
        ArgumentException.ThrowIfNullOrWhiteSpace(command.Destination.ShortKey);
        byte[] bytes = MarkdownContent.DecodeUpload(command.ContentBase64, command.ContentText);
        var document = MarkdownDocument.Create(candidateId, command.FileName, bytes.Length, command.Title, command.Description);
        var digest = Convert.ToHexString(SHA256.HashData(bytes));
        // Explicit field order keeps equality independent of JSON object member order.
        string[] identity = ["index-upload-v1", command.Destination.WorkspaceId.ToString("D"), command.Destination.ShortKey,
            command.FolderId.ToString("D"), document.OriginalFileName, document.Title, document.Description, digest];
        var hash = Convert.ToHexString(SHA256.HashData(JsonSerializer.SerializeToUtf8Bytes(identity)));
        return new(command, document, bytes, digest, hash);
    }

    /// <summary>
    /// Changes only the generated candidate after a collision, preserving request equality.
    /// </summary>
    public AdmittedUpload WithDocumentId(DocumentId candidateId) => this with
    {
        Document = MarkdownDocument.Create(candidateId, Document.OriginalFileName, Document.Size, Document.Title, Document.Description)
    };
}

/// <summary>
/// Acknowledges the original committed destination without presenting old metadata as current.
/// </summary>
/// <param name="UploadId">The upload ID the caller sent.</param>
/// <param name="Destination">The index the document was stored in.</param>
/// <param name="DocumentId">Document ID of the stored document.</param>
/// <param name="FolderId">ID of the folder that holds the document.</param>
/// <param name="OriginalFileName">Filename the document was stored under.</param>
/// <param name="Size">Size of the stored file in bytes.</param>
public sealed record UploadReceipt(
    Guid UploadId,
    IndexDestination Destination,
    string DocumentId,
    Guid FolderId,
    string OriginalFileName,
    long Size);

/// <summary>
/// Separates a durable acknowledgement from new-document follow-up work.
/// </summary>
/// <param name="Receipt">Receipt of the stored upload. It is an acknowledgement; the index sources hold the current title and description.</param>
/// <param name="Created">True when this call stored the document; false when an earlier call with the same upload ID already did.</param>
public sealed record UploadResult(UploadReceipt Receipt, bool Created);

/// <summary>
/// Makes a generated identity collision distinct from a committed or replayed upload.
/// </summary>
public abstract record UploadStoreResult
{
    private UploadStoreResult() { }

    /// <summary>
    /// Returns a receipt after commit or an identical retry.
    /// </summary>
    public sealed record Committed(UploadReceipt Receipt, bool Created) : UploadStoreResult;

    /// <summary>
    /// Confirms that the candidate identity changed no retained rows.
    /// </summary>
    public sealed record IdentityCollision : UploadStoreResult;
}
