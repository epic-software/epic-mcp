namespace Epic.Reviews.Data.Sql.Projections;

/// <summary>
/// Holds one Finding of a listing, without its evidence.
/// </summary>
/// <remarks>A query result, not a table. It is never tracked or saved.</remarks>
internal sealed class FindingListingRow
{
    /// <summary>
    /// The retained Finding identity.
    /// </summary>
    public required string FindingId { get; init; }

    /// <summary>
    /// The title of the current revision.
    /// </summary>
    public required string Title { get; init; }

    /// <summary>
    /// The short description of the current revision.
    /// </summary>
    public required string ShortDescription { get; init; }

    /// <summary>
    /// The creation time in UTC ticks.
    /// </summary>
    public required long CreatedUtcTicks { get; init; }

    /// <summary>
    /// The offset of the creation time from UTC, in minutes.
    /// </summary>
    public required short CreatedOffsetMinutes { get; init; }

    /// <summary>
    /// The key of the registration that created the Finding, or null when it came from an accepted Flag.
    /// </summary>
    public string? OperationKey { get; init; }
}
