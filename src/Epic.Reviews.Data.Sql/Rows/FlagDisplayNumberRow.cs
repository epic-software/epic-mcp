namespace Epic.Reviews.Data.Sql.Rows;

/// <summary>
/// Stores the number the database assigned to a Flag for its display identity.
/// </summary>
internal sealed class FlagDisplayNumberRow
{
    /// <summary>
    /// The number the database assigns when the row is saved. The key.
    /// </summary>
    public long Number { get; private set; }

    /// <summary>
    /// The identity of the numbered Flag.
    /// </summary>
    public required string FlagId { get; init; }
}
