namespace Epic.Reviews.Data.Sql.Rows;

/// <summary>
/// Stores the replay receipt of one Finding registration.
/// </summary>
internal sealed class FindingRegistrationReceiptRow
{
    /// <summary>
    /// The operation key of the registration. The key.
    /// </summary>
    public required string OperationKey { get; init; }

    /// <summary>
    /// The fingerprint of the registration request, 32 bytes. A replay must present the same one.
    /// </summary>
    public required byte[] RequestFingerprint { get; init; }

    /// <summary>
    /// The identity of the Finding the registration created.
    /// </summary>
    public required string FindingId { get; init; }

    /// <summary>
    /// The time recorded for the registration in UTC ticks.
    /// The adapter writes the creation time of the Finding.
    /// </summary>
    public required long CommittedUtcTicks { get; init; }

    /// <summary>
    /// The offset of the recorded time from UTC, in minutes.
    /// </summary>
    public required short CommittedOffsetMinutes { get; init; }
}
