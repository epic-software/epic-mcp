using Epic.Labs.Findings.Domain;

namespace Epic.Infra.Sql.Findings;

/// <summary>
/// Retains the operation receipt independently of the Finding's business state.
/// </summary>
internal sealed class RegistrationReceiptRow
{
    public required string OperationKey { get; init; }
    public required byte[] RequestFingerprint { get; init; }
    public required FindingId FindingId { get; init; }
    public long CommittedUtcTicks { get; init; }
    public short CommittedOffsetMinutes { get; init; }
    public Finding Finding { get; set; } = null!;
}

/// <summary>
/// Keeps Flag display numbering independent of aggregate identity.
/// </summary>
internal sealed record FlagDisplayNumber(Epic.Labs.Findings.Domain.Flag.FlagId FlagId, long Number = 0)
{
    /// <summary>Formats the stable identifier used in Workspace and registration receipts.</summary>
    internal static string Format(long number) => FormattableString.Invariant($"FLG-{number:D4}");
}
