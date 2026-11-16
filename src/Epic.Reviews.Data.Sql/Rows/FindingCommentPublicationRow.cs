using Epic.Reviews.Contracts;

namespace Epic.Reviews.Data.Sql.Rows;

/// <summary>
/// Stores one attempt to publish a Finding comment and its latest outcome.
/// </summary>
/// <remarks>Publication state is kept apart from the Finding so provider threads never become Finding-owned notes.</remarks>
internal sealed class FindingCommentPublicationRow
{
    public required string OperationKey { get; init; }

    public required string FindingId { get; init; }

    public required byte[] RequestFingerprint { get; init; }

    public required FindingCommentStatus Status { get; set; }

    public required string ReceiptJson { get; set; }
}
