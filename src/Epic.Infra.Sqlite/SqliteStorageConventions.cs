using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Storage.ValueConversion;

namespace Epic.Infra.Sqlite;

/// <summary>
/// Keeps the representations of identities and instants equal in runtime and deployment models.
/// </summary>
public static class SqliteStorageConventions
{
    /// <summary>
    /// Applies canonical GUID text and integer UTC ticks, including nullable columns.
    /// </summary>
    public static void Configure(ModelConfigurationBuilder conventions)
    {
        conventions.Properties<Guid>().HaveConversion<SqliteGuidConverter>().HaveColumnType("TEXT");
        conventions.Properties<DateTime>().HaveConversion<SqliteUtcDateTimeConverter>().HaveColumnType("INTEGER");
        conventions.Properties<DateTimeOffset>().HaveConversion<SqliteUtcOffsetConverter>().HaveColumnType("INTEGER");
    }
}

/// <summary>
/// Stores a timestamp already normalized to UTC and restores its kind when reading.
/// </summary>
internal sealed class SqliteUtcDateTimeConverter() : ValueConverter<DateTime, long>(
    value => SqliteUtcTimestamp.Write(value), value => SqliteUtcTimestamp.Read(value));

/// <summary>
/// Stores an offset-bearing instant at its UTC equivalent.
/// </summary>
internal sealed class SqliteUtcOffsetConverter() : ValueConverter<DateTimeOffset, long>(
    value => value.UtcTicks, value => new DateTimeOffset(SqliteUtcTimestamp.Read(value)));

/// <summary>
/// Applies the same tick range and UTC rule to both timestamp converters.
/// </summary>
internal static class SqliteUtcTimestamp
{
    /// <summary>
    /// Keeps local or unspecified wall time from being persisted as UTC.
    /// </summary>
    internal static long Write(DateTime value) => value.Kind == DateTimeKind.Utc
        ? value.Ticks
        : throw new ArgumentException("SQLite timestamps must be expressed in UTC.", nameof(value));

    /// <summary>
    /// Identifies a damaged stored instant before constructing a timestamp.
    /// </summary>
    internal static DateTime Read(long value) => value >= DateTime.MinValue.Ticks && value <= DateTime.MaxValue.Ticks
        ? new DateTime(value, DateTimeKind.Utc)
        : throw new InvalidDataException("A SQLite timestamp is outside the .NET UTC tick range.");
}
