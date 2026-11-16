namespace Epic.Reviews.Data.Sql.Rows;

/// <summary>
/// Stores the terminal verdict of a Flag with its provenance.
/// </summary>
internal sealed class FlagDecisionRow
{
    /// <summary>
    /// The value of <see cref="Outcome"/> for a verdict that established a Finding.
    /// </summary>
    internal const string Accepted = "Accepted";

    /// <summary>
    /// The value of <see cref="Outcome"/> for a verdict that established none.
    /// </summary>
    internal const string Dismissed = "Dismissed";

    public required string FlagId { get; init; }

    public required string RepositoryId { get; init; }

    public required string ReviewedRevisionId { get; init; }

    public string? FindingInitialRevisionId { get; init; }

    public required string Outcome { get; init; }

    public required string OperationKey { get; init; }

    public required string DecidedBy { get; init; }

    public required long DecidedUtcTicks { get; init; }

    public required short DecidedOffsetMinutes { get; init; }

    public string? FindingId { get; init; }

    public string? AcceptedRevisionJson { get; init; }

    public string? Reason { get; init; }
}
