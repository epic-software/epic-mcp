using Epic.Reviews.Domain;
using DomainFinding = Epic.Reviews.Domain.Finding;

namespace Epic.Reviews.Data.Sql;

/// <summary>
/// Retains the operation receipt independently of the Finding's business state.
/// </summary>
internal sealed class RegistrationReceiptRow
{
    /// <summary>
    /// Reserves the caller's replay identity independently of the generated Finding identity.
    /// </summary>
    public required string OperationKey { get; init; }
    /// <summary>
    /// Retains the 32-byte SHA-256 request fingerprint used to reject a changed operation replay.
    /// </summary>
    public required byte[] RequestFingerprint { get; init; }
    /// <summary>
    /// Identifies the Finding created by the original registration.
    /// </summary>
    public required FindingId FindingId { get; init; }
    /// <summary>
    /// Retains the original commit instant in 100-nanosecond UTC ticks since 0001-01-01.
    /// </summary>
    public long CommittedUtcTicks { get; init; }
    /// <summary>
    /// Retains the original commit timestamp's offset from UTC in minutes.
    /// </summary>
    public short CommittedOffsetMinutes { get; init; }
    /// <summary>
    /// Loads the registered aggregate for replay reconciliation without replaying its transitions.
    /// </summary>
    public DomainFinding Finding { get; set; } = null!;
}

/// <summary>
/// Keeps Flag display numbering independent of aggregate identity.
/// </summary>
internal sealed record FlagDisplayNumber(Epic.Reviews.Domain.Flag.FlagId FlagId, long Number = 0)
{
    /// <summary>
    /// Formats the stable identifier used in Workspace and registration receipts.
    /// </summary>
    internal static string Format(long number) => FormattableString.Invariant($"FLG-{number:D4}");
}
