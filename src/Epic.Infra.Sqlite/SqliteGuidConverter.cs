using System.Reflection;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata;
using Microsoft.EntityFrameworkCore.Storage.ValueConversion;

namespace Epic.Infra.Sqlite;

/// <summary>
/// Uses the same canonical text identity at both ends of cross-module SQLite keys.
/// </summary>
public sealed class SqliteGuidConverter() : ValueConverter<Guid, string>(id => id.ToString("D"), stored => Read(stored))
{
    /// <summary>
    /// Stores domain-supplied GUIDs as text on the rows owned by one assembly.
    /// </summary>
    public static void ConfigureIdentities(ModelBuilder model, Assembly owner)
    {
        var converter = new SqliteGuidConverter();
        foreach (IMutableProperty identity in model.Model.GetEntityTypes().Where(type => type.ClrType.Assembly == owner)
            .SelectMany(type => type.GetProperties()).Where(property => property.ClrType == typeof(Guid) || property.ClrType == typeof(Guid?)))
        {
            identity.SetValueConverter(converter);
            // EF would otherwise generate an ID when a single-column GUID key is empty.
            identity.ValueGenerated = ValueGenerated.Never;
        }
    }

    private static Guid Read(string stored) => Guid.TryParseExact(stored, "D", out Guid id)
        ? id
        : throw new InvalidDataException("The SQLite row contains an invalid identity.");
}
