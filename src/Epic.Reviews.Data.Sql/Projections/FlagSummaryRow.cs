namespace Epic.Reviews.Data.Sql.Projections;

/// <summary>
/// Holds one Flag of an inventory page, with its own raising provenance and its verdict when it has one.
/// </summary>
/// <remarks>A query result, not a table. It is never tracked or saved.</remarks>
internal sealed class FlagSummaryRow : SummaryRow
{
    public required string RaiserName { get; init; }

    public required long RaisedTicks { get; init; }

    public required short RaisedOffset { get; init; }

    public required string State { get; init; }

    public string? FindingId { get; init; }

    public string? DecidedBy { get; init; }

    public long? DecidedTicks { get; init; }

    public short? DecidedOffset { get; init; }
}
