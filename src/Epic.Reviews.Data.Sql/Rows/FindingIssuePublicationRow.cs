using Epic.Reviews.Contracts;

namespace Epic.Reviews.Data.Sql.Rows;

/// <summary>
/// Stores one attempt to open an issue for a Finding and its latest outcome.
/// </summary>
/// <remarks>The issue lives at the provider. The row keeps what was sent and what came back, apart from the Finding.</remarks>
internal sealed class FindingIssuePublicationRow
{
    /// <summary>
    /// The operation key of the issue as GUID text. The key.
    /// </summary>
    public required string OperationKey { get; init; }

    /// <summary>
    /// The identity of the Finding the issue is about.
    /// </summary>
    public required string FindingId { get; init; }

    /// <summary>
    /// The fingerprint of the title, the text, the confirmed visibility and the target repository, 32 bytes.
    /// A replay must present the same one.
    /// </summary>
    public required byte[] RequestFingerprint { get; init; }

    /// <summary>
    /// The latest outcome of the attempt. Stored under frozen names.
    /// </summary>
    public required FindingIssueStatus Status { get; set; }

    /// <summary>
    /// The stored document of the latest receipt.
    /// </summary>
    public required string ReceiptJson { get; set; }
}
