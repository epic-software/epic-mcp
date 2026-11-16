namespace Epic.Reviews.Data.Sql.Projections;

/// <summary>
/// Holds one Flag of an inventory page, with its own raising provenance and its verdict when it has one.
/// </summary>
/// <remarks>A query result, not a table. It is never tracked or saved.</remarks>
internal sealed class FlagSummaryRow : SummaryRow
{
    /// <summary>
    /// The attribution of who raised the Flag.
    /// </summary>
    public required string RaiserName { get; init; }

    /// <summary>
    /// The raising time in UTC ticks.
    /// </summary>
    public required long RaisedTicks { get; init; }

    /// <summary>
    /// The offset of the raising time from UTC, in minutes.
    /// </summary>
    public required short RaisedOffset { get; init; }

    /// <summary>
    /// The lifecycle state as stored text.
    /// </summary>
    public required string State { get; init; }

    /// <summary>
    /// The identity of the Finding an acceptance established, or null without an acceptance.
    /// </summary>
    public string? FindingId { get; init; }

    /// <summary>
    /// The attribution of who decided, or null while the Flag has no verdict.
    /// </summary>
    public string? DecidedBy { get; init; }

    /// <summary>
    /// The decision time in UTC ticks, or null while the Flag has no verdict.
    /// </summary>
    public long? DecidedTicks { get; init; }

    /// <summary>
    /// The offset of the decision time from UTC, in minutes, or null while the Flag has no verdict.
    /// </summary>
    public short? DecidedOffset { get; init; }
}
