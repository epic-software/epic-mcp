using Microsoft.EntityFrameworkCore.Storage.ValueConversion;

namespace Epic.Reviews.Data.Sql.StoredFormats;

/// <summary>
/// SQLite orders integer UTC ticks chronologically and retains all seven fractional digits.
/// </summary>
internal sealed class UtcTimestamp() : ValueConverter<DateTime, long>(
    instant => instant.Ticks,
    ticks => new DateTime(ticks, DateTimeKind.Utc));
