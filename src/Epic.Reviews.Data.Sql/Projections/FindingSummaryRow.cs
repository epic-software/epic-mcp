namespace Epic.Reviews.Data.Sql.Projections;

/// <summary>
/// Holds one Finding of an inventory page, with the raising provenance of the Flag it came from when it came from one.
/// </summary>
/// <remarks>A query result, not a table. It is never tracked or saved.</remarks>
internal sealed class FindingSummaryRow : SummaryRow
{
    /// <summary>
    /// The identity of the Flag whose acceptance established the Finding,
    /// or null for a direct registration.
    /// </summary>
    public string? SourceFlagId { get; init; }

    /// <summary>
    /// The identity of the revision the Finding was established with.
    /// </summary>
    public required string InitialRevisionId { get; init; }

    /// <summary>
    /// The creation time in UTC ticks.
    /// </summary>
    public required long CreatedTicks { get; init; }

    /// <summary>
    /// The offset of the creation time from UTC, in minutes.
    /// </summary>
    public required short CreatedOffset { get; init; }

    /// <summary>
    /// The time of the last transition in UTC ticks.
    /// </summary>
    public required long UpdatedTicks { get; init; }

    /// <summary>
    /// The offset of the last transition from UTC, in minutes.
    /// </summary>
    public required short UpdatedOffset { get; init; }

    /// <summary>
    /// The attribution of who raised the source Flag, or null without a source Flag.
    /// </summary>
    public string? RaiserName { get; init; }

    /// <summary>
    /// The raising time of the source Flag in UTC ticks, or null without a source Flag.
    /// </summary>
    public long? RaisedTicks { get; init; }

    /// <summary>
    /// The offset of that raising time from UTC, in minutes, or null without a source Flag.
    /// </summary>
    public short? RaisedOffset { get; init; }

    /// <summary>
    /// The display number of the source Flag, or null without a source Flag.
    /// </summary>
    public long? FlagNumber { get; init; }
}
