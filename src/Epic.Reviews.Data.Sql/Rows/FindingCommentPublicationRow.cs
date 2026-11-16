using Epic.Reviews.Contracts;

namespace Epic.Reviews.Data.Sql.Rows;

/// <summary>
/// Stores one attempt to publish a Finding comment and its latest outcome.
/// </summary>
/// <remarks>Publication state is kept apart from the Finding so provider threads never become Finding-owned notes.</remarks>
internal sealed class FindingCommentPublicationRow
{
    /// <summary>
    /// The operation key of the comment as GUID text. The key.
    /// </summary>
    public required string OperationKey { get; init; }

    /// <summary>
    /// The identity of the Finding the comment is about.
    /// </summary>
    public required string FindingId { get; init; }

    /// <summary>
    /// The fingerprint of the comment content and placement, 32 bytes.
    /// A replay must present the same one.
    /// </summary>
    public required byte[] RequestFingerprint { get; init; }

    /// <summary>
    /// The latest outcome of the attempt. Stored under frozen names.
    /// </summary>
    public required FindingCommentStatus Status { get; set; }

    /// <summary>
    /// The stored document of the latest receipt.
    /// </summary>
    public required string ReceiptJson { get; set; }
}
