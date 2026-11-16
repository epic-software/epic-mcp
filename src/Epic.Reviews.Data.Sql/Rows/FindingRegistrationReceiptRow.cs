namespace Epic.Reviews.Data.Sql.Rows;

/// <summary>
/// Stores the replay receipt of one Finding registration.
/// </summary>
internal sealed class FindingRegistrationReceiptRow
{
    public required string OperationKey { get; init; }

    public required byte[] RequestFingerprint { get; init; }

    public required string FindingId { get; init; }

    public required long CommittedUtcTicks { get; init; }

    public required short CommittedOffsetMinutes { get; init; }
}
