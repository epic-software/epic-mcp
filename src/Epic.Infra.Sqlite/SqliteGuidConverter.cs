using Microsoft.EntityFrameworkCore.Storage.ValueConversion;

namespace Epic.Infra.Sqlite;

/// <summary>
/// Uses the same canonical text identity at both ends of cross-module SQLite keys.
/// </summary>
public sealed class SqliteGuidConverter() : ValueConverter<Guid, string>(id => id.ToString("D"), stored => Read(stored))
{
    private static Guid Read(string stored) => Guid.TryParseExact(stored, "D", out Guid id)
        ? id
        : throw new InvalidDataException("The SQLite row contains an invalid identity.");
}
