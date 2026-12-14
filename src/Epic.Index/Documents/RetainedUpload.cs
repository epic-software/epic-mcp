namespace Epic.Index;

/// <summary>
/// What a storage retains of a committed upload.
/// </summary>
/// <param name="indexKey">The key of the index that got the document.</param>
/// <param name="documentId">The identity the document got.</param>
/// <param name="requestHash">The hash of the request that committed.</param>
/// <param name="readReceipt">Reads the receipt as it is stored. It fails when the stored receipt cannot be read.</param>
public sealed class RetainedUpload(string indexKey, string documentId, string requestHash, Func<UploadReceipt> readReceipt)
{
    /// <summary>
    /// The key of the index that got the document.
    /// </summary>
    public string IndexKey { get; } = indexKey;

    /// <summary>
    /// The identity the document got.
    /// </summary>
    public string DocumentId { get; } = documentId;

    /// <summary>
    /// The hash of the request that committed.
    /// </summary>
    public string RequestHash { get; } = requestHash;

    /// <summary>
    /// Reads the receipt the first caller got.
    /// </summary>
    /// <returns>The stored receipt.</returns>
    /// <remarks>
    /// Read only for a request with the same hash: a receipt that cannot be read then fails the request, and a
    /// request that the hash already tells apart is answered without it.
    /// </remarks>
    public UploadReceipt ReadReceipt() => readReceipt();
}
