namespace Epic.Reviews.Data.Sql.Projections;

/// <summary>
/// Holds one Finding of an inventory page, with the raising provenance of the Flag it came from when it came from one.
/// </summary>
/// <remarks>A query result, not a table. It is never tracked or saved.</remarks>
internal sealed class FindingSummaryRow : SummaryRow
{
    public string? SourceFlagId { get; init; }

    public required string InitialRevisionId { get; init; }

    public required long CreatedTicks { get; init; }

    public required short CreatedOffset { get; init; }

    public required long UpdatedTicks { get; init; }

    public required short UpdatedOffset { get; init; }

    public string? RaiserName { get; init; }

    public long? RaisedTicks { get; init; }

    public short? RaisedOffset { get; init; }

    public long? FlagNumber { get; init; }
}
