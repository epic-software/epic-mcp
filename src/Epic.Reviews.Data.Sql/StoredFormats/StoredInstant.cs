namespace Epic.Reviews.Data.Sql.StoredFormats;

/// <summary>
/// Converts between the timestamp columns and the instant with offset they store.
/// </summary>
/// <remarks>
/// SQLite has no native type for a <see cref="DateTimeOffset"/>, and the EF Core provider does not
/// translate ordering or comparison of such a column to SQL. So an instant that queries sort on is
/// stored as UTC ticks plus the original offset in minutes.
/// </remarks>
internal static class StoredInstant
{
    /// <summary>
    /// Reads the UTC ticks column of an instant.
    /// </summary>
    /// <param name="value">The instant.</param>
    /// <returns>100-nanosecond ticks since 0001-01-01 in UTC.</returns>
    internal static long Ticks(DateTimeOffset value) => value.UtcTicks;

    /// <summary>
    /// Reads the offset column of an instant.
    /// </summary>
    /// <param name="value">The instant.</param>
    /// <returns>The offset from UTC in whole minutes.</returns>
    internal static short OffsetMinutes(DateTimeOffset value) => (short)value.Offset.TotalMinutes;

    /// <summary>
    /// Restores an instant with its original offset from its two columns.
    /// </summary>
    /// <param name="utcTicks">The UTC ticks column.</param>
    /// <param name="offsetMinutes">The offset column.</param>
    /// <returns>The instant in its original offset.</returns>
    internal static DateTimeOffset Read(long utcTicks, short offsetMinutes) =>
        new DateTimeOffset(utcTicks, TimeSpan.Zero).ToOffset(TimeSpan.FromMinutes(offsetMinutes));
}
