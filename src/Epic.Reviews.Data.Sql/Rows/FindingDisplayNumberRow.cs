namespace Epic.Reviews.Data.Sql.Rows;

/// <summary>
/// Stores the number the database assigned to a Finding for its display identity.
/// </summary>
internal sealed class FindingDisplayNumberRow
{
    public long Number { get; private set; }

    public required string FindingId { get; init; }
}
