namespace Epic.Reviews.Data.Sql.Rows;

/// <summary>
/// Stores the number the database assigned to a Flag for its display identity.
/// </summary>
internal sealed class FlagDisplayNumberRow
{
    public long Number { get; private set; }

    public required string FlagId { get; init; }
}
