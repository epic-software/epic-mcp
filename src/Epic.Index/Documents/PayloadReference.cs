using System.Security.Cryptography;
using Epic.Index.Domain;

namespace Epic.Index;

/// <summary>
/// Names the bytes of one document for the storage that keeps them, and holds what they must match.
/// </summary>
/// <param name="WorkspaceId">The workspace that owns the document. The use case found it served before it made the reference.</param>
/// <param name="ShortKey">The workspace-relative key of the index.</param>
/// <param name="DocumentId">The document identity within the index.</param>
/// <param name="Digest">The SHA-256 digest of the bytes, as uppercase hexadecimal.</param>
/// <param name="Size">The length of the bytes.</param>
public sealed record PayloadReference(Guid WorkspaceId, string ShortKey, string DocumentId, string Digest, long Size)
{
    // The bytes under a reference are not those of the upload: another length, or another digest.
    private const string Mismatch = "The stored Markdown no longer matches its upload.";

    /// <summary>
    /// Makes the reference of a retained document.
    /// </summary>
    /// <param name="scope">The workspace of the unit that found the document.</param>
    /// <param name="shortKey">The workspace-relative key of the index.</param>
    /// <param name="retained">The document as the storage retains it.</param>
    /// <returns>The reference of its bytes.</returns>
    public static PayloadReference Of(IndexScope scope, string shortKey, RetainedDocument retained)
    {
        ArgumentNullException.ThrowIfNull(retained);
        return new(scope.WorkspaceId, shortKey, retained.Document.Id, retained.Digest, retained.Document.Size);
    }

    /// <summary>
    /// Admits bytes that a storage kept only when they are the bytes of the upload.
    /// </summary>
    /// <param name="stored">The bytes as they are kept, or null when none are.</param>
    /// <returns>The verified bytes.</returns>
    /// <exception cref="IndexStorageException">No bytes are kept, or they differ from the upload in length or digest.</exception>
    public byte[] Verify(byte[]? stored)
    {
        byte[] bytes = stored ?? throw new IndexStorageException("The stored Markdown payload is missing.");
        return bytes.Length == Size && bytes.Length <= MarkdownDocument.MaximumSize
            && string.Equals(Convert.ToHexString(SHA256.HashData(bytes)), Digest, StringComparison.Ordinal)
            ? bytes
            : throw new IndexStorageException(Mismatch);
    }
}
