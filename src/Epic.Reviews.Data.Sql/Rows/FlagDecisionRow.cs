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

    /// <summary>
    /// The identity of the decided Flag. The key.
    /// </summary>
    public required string FlagId { get; init; }

    /// <summary>
    /// The stored identity of the catalog repository of the Flag.
    /// </summary>
    public required string RepositoryId { get; init; }

    /// <summary>
    /// The identity of the revision the verdict was given on.
    /// </summary>
    public required string ReviewedRevisionId { get; init; }

    /// <summary>
    /// The identity of the initial revision of the Finding an acceptance established,
    /// or null for a dismissal.
    /// </summary>
    public string? FindingInitialRevisionId { get; init; }

    /// <summary>
    /// The verdict: <see cref="Accepted"/> or <see cref="Dismissed"/>.
    /// </summary>
    public required string Outcome { get; init; }

    /// <summary>
    /// The operation key of the decision.
    /// </summary>
    public required string OperationKey { get; init; }

    /// <summary>
    /// The attribution of who decided.
    /// </summary>
    public required string DecidedBy { get; init; }

    /// <summary>
    /// The decision time in UTC ticks.
    /// </summary>
    public required long DecidedUtcTicks { get; init; }

    /// <summary>
    /// The offset of the decision time from UTC, in minutes.
    /// </summary>
    public required short DecidedOffsetMinutes { get; init; }

    /// <summary>
    /// The identity of the Finding an acceptance established, or null for a dismissal.
    /// </summary>
    public string? FindingId { get; init; }

    /// <summary>
    /// The stored document of the accepted revision reference, or null for a dismissal.
    /// </summary>
    public string? AcceptedRevisionJson { get; init; }

    /// <summary>
    /// The explanation of a dismissal, or null when none was given.
    /// </summary>
    public string? Reason { get; init; }
}
