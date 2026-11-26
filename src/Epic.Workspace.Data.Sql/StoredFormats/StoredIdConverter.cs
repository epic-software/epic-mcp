using Microsoft.EntityFrameworkCore.Storage.ValueConversion;

namespace Epic.Workspace.Data.Sql.StoredFormats;

/// <summary>
/// Stores the identities of Workspace rows as text.
/// </summary>
/// <remarks>
/// The stored form is the lowercase, hyphenated form of the identity. Left to itself the SQLite provider
/// writes an identity in uppercase, which does not match the rows that are stored already, so every
/// identity column needs this converter. Other modules store the repository and workspace identities of
/// their own rows in the same form and compare them as text. A stored text in any other form is damaged
/// data. Instances hold no state and are safe from any thread.
/// </remarks>
internal sealed class StoredIdConverter() : ValueConverter<Guid, string>(id => Write(id), stored => Read(stored))
{
    private const string Format = "D";

    private static string Write(Guid id) => id.ToString(Format);

    private static Guid Read(string stored) => Guid.TryParseExact(stored, Format, out Guid id)
        ? id
        : throw new InvalidDataException("A stored Workspace row holds an invalid identity.");
}
